package com.ldvn.ime;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.inputmethodservice.InputMethodService;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.util.Base64;
import android.view.KeyEvent;
import android.view.View;
import android.view.inputmethod.EditorInfo;
import android.view.inputmethod.InputConnection;

import java.io.BufferedReader;
import java.io.BufferedWriter;
import java.io.IOException;
import java.io.InputStreamReader;
import java.io.OutputStreamWriter;
import java.net.InetAddress;
import java.net.ServerSocket;
import java.net.Socket;
import java.nio.charset.StandardCharsets;
import java.util.concurrent.BlockingQueue;
import java.util.concurrent.LinkedBlockingQueue;

public class LdVnImeService extends InputMethodService {
    public static final int PORT = 28991;
    private static final String ACTION_EMU_IME = "android.intent.action.EMU_IME_ACTION";
    private static final String ACTION_EMU_IME_NOTICE = "android.intent.action.EMU_IME_NOTICE";

    private Handler mainHandler;
    private ServerSocket serverSocket;
    private Thread serverThread;
    private Thread senderThread;
    private volatile boolean running = false;
    private volatile boolean activeInput = false;

    private final Object clientLock = new Object();
    private Socket activeClient;
    private BufferedWriter activeWriter;
    private final BlockingQueue<String> outboundQueue = new LinkedBlockingQueue<>();

    private final BroadcastReceiver emuReceiver = new BroadcastReceiver() {
        @Override
        public void onReceive(Context context, Intent intent) {
            if (intent == null || !ACTION_EMU_IME.equals(intent.getAction())) {
                return;
            }
            int actionId = intent.getIntExtra("actionId", 0);
            String text = intent.getStringExtra("text");
            switch (actionId) {
                case 1:
                    if (text != null) doComposing(text);
                    break;
                case 2:
                    if (text != null) doLegacyCommit(text);
                    break;
                case 3:
                    doFinishComposing();
                    break;
                case 4:
                    int start = intent.getIntExtra("start", 0);
                    int end = intent.getIntExtra("end", 0);
                    doSetComposingRegion(start, end);
                    break;
                case 8:
                case 9:
                    doPerformAction(actionId);
                    break;
                default:
                    break;
            }
        }
    };

    @Override
    public void onCreate() {
        super.onCreate();
        mainHandler = new Handler(Looper.getMainLooper());
        registerReceiver(emuReceiver, new IntentFilter(ACTION_EMU_IME));
        startSocketServer();
    }

    @Override
    public void onDestroy() {
        running = false;
        try {
            unregisterReceiver(emuReceiver);
        } catch (Exception ignored) {
        }
        closeActiveClient();
        if (serverSocket != null) {
            try {
                serverSocket.close();
            } catch (IOException ignored) {
            }
        }
        super.onDestroy();
    }

    @Override
    public View onCreateInputView() {
        return null;
    }

    @Override
    public boolean onEvaluateInputViewShown() {
        return false;
    }

    @Override
    public boolean onEvaluateFullscreenMode() {
        return false;
    }

    @Override
    public void onStartInput(EditorInfo attribute, boolean restarting) {
        super.onStartInput(attribute, restarting);
        boolean isTextField = attribute != null && attribute.inputType != EditorInfo.TYPE_NULL;
        activeInput = isTextField;
        sendEmuNotice(isTextField, attribute);
        notifyClientStatus(isTextField);
    }

    @Override
    public void onFinishInput() {
        activeInput = false;
        sendEmuNotice(false, null);
        notifyClientStatus(false);
        super.onFinishInput();
    }

    private void sendEmuNotice(boolean enable, EditorInfo ei) {
        try {
            Intent intent = new Intent(ACTION_EMU_IME_NOTICE);
            intent.putExtra("noticeId", 1);
            intent.putExtra("enable", enable);
            intent.putExtra("startInput", enable);
            int inputType = ei != null ? ei.inputType : 0;
            int imeOptions = ei != null ? ei.imeOptions : 0;
            int variation = inputType & android.text.InputType.TYPE_MASK_VARIATION;
            boolean isPwd = variation == android.text.InputType.TYPE_TEXT_VARIATION_PASSWORD
                    || variation == android.text.InputType.TYPE_TEXT_VARIATION_VISIBLE_PASSWORD
                    || variation == android.text.InputType.TYPE_TEXT_VARIATION_WEB_PASSWORD
                    || variation == android.text.InputType.TYPE_NUMBER_VARIATION_PASSWORD;
            intent.putExtra("password", isPwd);
            intent.putExtra("inputType", inputType);
            intent.putExtra("imeOptions", imeOptions);
            intent.putExtra("disableComposing", false);
            sendBroadcast(intent);
        } catch (Exception ignored) {
        }
    }

    private void startSocketServer() {
        running = true;
        senderThread = new Thread(new Runnable() {
            @Override
            public void run() {
                while (running) {
                    try {
                        String line = outboundQueue.take();
                        writeLineToClient(line);
                    } catch (InterruptedException ignored) {
                        if (!running) break;
                    }
                }
            }
        }, "LdVnImeSender");
        senderThread.setDaemon(true);
        senderThread.start();

        serverThread = new Thread(new Runnable() {
            @Override
            public void run() {
                try {
                    serverSocket = new ServerSocket();
                    serverSocket.setReuseAddress(true);
                    serverSocket.bind(new java.net.InetSocketAddress(InetAddress.getByName("127.0.0.1"), PORT));
                } catch (IOException e) {
                    return;
                }

                while (running) {
                    try {
                        Socket client = serverSocket.accept();
                        client.setTcpNoDelay(true);
                        handleClient(client);
                    } catch (IOException ignored) {
                        if (!running) break;
                    }
                }
            }
        }, "LdVnImeSocket");
        serverThread.setDaemon(true);
        serverThread.start();
    }

    private void handleClient(final Socket client) {
        closeActiveClient();
        BufferedReader reader = null;
        BufferedWriter writer = null;
        try {
            reader = new BufferedReader(new InputStreamReader(client.getInputStream(), StandardCharsets.UTF_8));
            writer = new BufferedWriter(new OutputStreamWriter(client.getOutputStream(), StandardCharsets.UTF_8));
            synchronized (clientLock) {
                activeClient = client;
                activeWriter = writer;
            }
            sendLineLocked("S\t" + (activeInput ? "1" : "0"));

            String line;
            while (running && (line = reader.readLine()) != null) {
                processCommand(line);
            }
        } catch (IOException ignored) {
        } finally {
            synchronized (clientLock) {
                if (activeClient == client) {
                    activeClient = null;
                    activeWriter = null;
                }
            }
            try {
                client.close();
            } catch (IOException ignored) {
            }
        }
    }

    private void closeActiveClient() {
        synchronized (clientLock) {
            if (activeClient != null) {
                try {
                    activeClient.close();
                } catch (IOException ignored) {
                }
                activeClient = null;
                activeWriter = null;
            }
        }
    }

    private void notifyClientStatus(boolean isActive) {
        sendLineLocked("S\t" + (isActive ? "1" : "0"));
    }

    private void sendLineLocked(String line) {
        outboundQueue.offer(line);
    }

    private void writeLineToClient(String line) {
        synchronized (clientLock) {
            if (activeWriter == null) return;
            try {
                activeWriter.write(line);
                activeWriter.write('\n');
                activeWriter.flush();
            } catch (IOException e) {
                closeActiveClient();
            }
        }
    }

    private void processCommand(final String line) {
        if (line.isEmpty()) return;
        if ("P".equals(line)) {
            sendLineLocked("OK\t" + (activeInput ? "1" : "0"));
            return;
        }
        final String[] parts = line.split("\t", -1);
        final String cmd = parts[0];

        if ("C".equals(cmd) && parts.length >= 3) {
            final int delCount;
            try {
                delCount = Integer.parseInt(parts[1]);
            } catch (NumberFormatException e) {
                return;
            }
            final String text;
            if (parts[2].isEmpty()) {
                text = "";
            } else {
                byte[] decoded = Base64.decode(parts[2], Base64.DEFAULT);
                text = new String(decoded, StandardCharsets.UTF_8);
            }
            mainHandler.post(new Runnable() {
                @Override
                public void run() {
                    applyAtomicEdit(delCount, text);
                }
            });
        } else if ("K".equals(cmd) && parts.length >= 2) {
            final int keyCode;
            try {
                keyCode = Integer.parseInt(parts[1]);
            } catch (NumberFormatException e) {
                return;
            }
            mainHandler.post(new Runnable() {
                @Override
                public void run() {
                    sendAndroidKey(keyCode);
                }
            });
        }
    }

    private void applyAtomicEdit(int delCount, String text) {
        InputConnection ic = getCurrentInputConnection();
        if (ic == null) return;
        ic.beginBatchEdit();
        try {
            if (delCount > 0) {
                ic.deleteSurroundingText(delCount, 0);
            }
            if (!text.isEmpty()) {
                ic.commitText(text, 1);
            }
        } finally {
            ic.endBatchEdit();
        }
    }

    private void sendAndroidKey(int keyCode) {
        InputConnection ic = getCurrentInputConnection();
        if (ic != null) {
            long now = SystemClock.uptimeMillis();
            ic.sendKeyEvent(new KeyEvent(now, now, KeyEvent.ACTION_DOWN, keyCode, 0));
            ic.sendKeyEvent(new KeyEvent(now, now, KeyEvent.ACTION_UP, keyCode, 0));
        } else {
            sendDownUpKeyEvents(keyCode);
        }
    }

    private void doComposing(String text) {
        InputConnection ic = getCurrentInputConnection();
        if (ic != null) {
            ic.setComposingText(text, 1);
        }
    }

    private void doFinishComposing() {
        InputConnection ic = getCurrentInputConnection();
        if (ic != null) {
            ic.finishComposingText();
        }
    }

    private void doSetComposingRegion(int start, int end) {
        InputConnection ic = getCurrentInputConnection();
        if (ic != null) {
            ic.setComposingRegion(start, end);
        }
    }

    private void doPerformAction(int actionId) {
        InputConnection ic = getCurrentInputConnection();
        if (ic != null) {
            ic.performEditorAction(actionId);
        }
    }

    private void doLegacyCommit(String raw) {
        InputConnection ic = getCurrentInputConnection();
        if (ic == null) return;
        String text = raw.replace("#ENTER#", "\f");
        if (text.indexOf('\b') < 0 && text.indexOf('\f') < 0) {
            ic.commitText(text, 1);
            return;
        }
        ic.beginBatchEdit();
        try {
            int i = 0;
            while (i < text.length()) {
                char c = text.charAt(i);
                if (c == '\b') {
                    int del = 0;
                    while (i < text.length() && text.charAt(i) == '\b') {
                        del++;
                        i++;
                    }
                    ic.deleteSurroundingText(del, 0);
                } else if (c == '\f') {
                    sendAndroidKey(KeyEvent.KEYCODE_ENTER);
                    i++;
                } else {
                    int start = i;
                    while (i < text.length() && text.charAt(i) != '\b' && text.charAt(i) != '\f') {
                        i++;
                    }
                    ic.commitText(text.substring(start, i), 1);
                }
            }
        } finally {
            ic.endBatchEdit();
        }
    }
}
