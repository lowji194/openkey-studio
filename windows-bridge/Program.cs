using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace LdVnBridge;

internal static class Program
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WH_MOUSE_LL = 14;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const uint LLKHF_INJECTED = 0x10;

    private const int VK_BACK = 0x08;
    private const int VK_TAB = 0x09;
    private const int VK_RETURN = 0x0D;
    private const int VK_SHIFT = 0x10;
    private const int VK_CONTROL = 0x11;
    private const int VK_MENU = 0x12; // Alt
    private const int VK_CAPITAL = 0x14;
    private const int VK_ESCAPE = 0x1B;
    private const int VK_SPACE = 0x20;
    private const int VK_LWIN = 0x5B;
    private const int VK_RWIN = 0x5C;

    private const int ANDROID_KEYCODE_ENTER = 66;
    private const int ANDROID_KEYCODE_DEL = 67;

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int nVirtKey);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern bool GetKeyboardState(byte[] lpKeyState);

    [DllImport("user32.dll")]
    private static extern int ToUnicode(uint wVirtKey, uint wScanCode, byte[] lpKeyState,
        [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pwszBuff, int cchBuff, uint wFlags);

    private static readonly TelexEngine Engine = new();
    private static readonly HashSet<uint> SwallowedKeys = new();
    private static LdConnection? _conn;
    private static NotifyIcon? _trayIcon;
    private static ToolStripMenuItem? _toggleItem;
    private static ToolStripMenuItem? _forceItem;
    private static ToolStripMenuItem? _statusItem;
    private static WindowsFormsSynchronizationContext? _uiSyncContext;

    private static volatile bool _vietnameseEnabled = true;
    private static volatile bool _forceWhenNoEditor = false;
    private static IntPtr _kbHook = IntPtr.Zero;
    private static IntPtr _mouseHook = IntPtr.Zero;
    private static HookProc? _kbProc;
    private static HookProc? _mouseProc;

    private static IntPtr _lastHwnd = IntPtr.Zero;
    private static bool _lastIsLdPlayer = false;

    [STAThread]
    private static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        string adbPath = args.Length > 0 ? args[0] : "adb";
        string serial = args.Length > 1 ? args[1] : "emulator-5554";

        _uiSyncContext = new WindowsFormsSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(_uiSyncContext);

        SetupTray();

        _conn = new LdConnection(adbPath, serial);
        _conn.StatusChanged += PostUpdateTrayUi;
        _conn.Start();

        _kbProc = KeyboardHookCallback;
        _mouseProc = MouseHookCallback;
        IntPtr hMod = GetModuleHandle(Process.GetCurrentProcess().MainModule?.ModuleName);
        _kbHook = SetWindowsHookEx(WH_KEYBOARD_LL, _kbProc, hMod, 0);
        _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, hMod, 0);

        Application.Run();

        if (_kbHook != IntPtr.Zero) UnhookWindowsHookEx(_kbHook);
        if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
        _conn.Dispose();
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
    }

    private static void SetupTray()
    {
        var menu = new ContextMenuStrip();
        _statusItem = new ToolStripMenuItem("LDPlayer: Connecting...") { Enabled = false };
        _toggleItem = new ToolStripMenuItem("Tiếng Việt (Alt+Z)", null, (_, _) =>
        {
            _vietnameseEnabled = !_vietnameseEnabled;
            Engine.Reset();
            UpdateTrayUi();
        })
        { Checked = true };

        _forceItem = new ToolStripMenuItem("Luôn gõ qua socket khi mở LDPlayer (Force)", null, (_, _) =>
        {
            _forceWhenNoEditor = !_forceWhenNoEditor;
            Engine.Reset();
            UpdateTrayUi();
        })
        { Checked = false };

        var exitItem = new ToolStripMenuItem("Thoát", null, (_, _) => Application.Exit());

        menu.Items.Add(_statusItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_toggleItem);
        menu.Items.Add(_forceItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exitItem);

        _trayIcon = new NotifyIcon
        {
            Visible = true,
            ContextMenuStrip = menu
        };
        _trayIcon.DoubleClick += (_, _) =>
        {
            _vietnameseEnabled = !_vietnameseEnabled;
            Engine.Reset();
            UpdateTrayUi();
        };
        UpdateTrayUi();
    }

    private static void PostUpdateTrayUi()
    {
        try
        {
            _uiSyncContext?.Post(_ => UpdateTrayUi(), null);
        }
        catch { }
    }

    private static void PostClipboardPaste()
    {
        try
        {
            _uiSyncContext?.Post(_ =>
            {
                try
                {
                    if (Clipboard.ContainsText())
                    {
                        string text = Clipboard.GetText();
                        if (!string.IsNullOrEmpty(text))
                        {
                            _conn?.SendCommit(0, text.Replace("\r\n", "\n"));
                            return;
                        }
                    }
                    _conn?.SendKey(279); // Android KEYCODE_PASTE fallback for non-text clipboard
                }
                catch { }
            }, null);
        }
        catch { }
    }

    private static void UpdateTrayUi()
    {
        if (_trayIcon == null || _toggleItem == null || _forceItem == null || _statusItem == null) return;

        bool conn = _conn?.IsConnected ?? false;
        bool active = _conn?.IsTextFieldActive ?? false;

        _toggleItem.Checked = _vietnameseEnabled;
        _forceItem.Checked = _forceWhenNoEditor;

        string stateText = !conn
            ? "LDPlayer: Chưa kết nối"
            : active ? "LDPlayer: Đang ở ô nhập liệu" : "LDPlayer: Chờ ô nhập liệu";
        _statusItem.Text = stateText;

        _trayIcon.Text = $"LD VN Bridge [{(_vietnameseEnabled ? "V" : "E")}] - {stateText}";
        var oldIcon = _trayIcon.Icon;
        _trayIcon.Icon = CreateLetterIcon(_vietnameseEnabled ? "V" : "E",
            _vietnameseEnabled ? (conn ? Color.FromArgb(200, 35, 35) : Color.FromArgb(180, 110, 20)) : Color.FromArgb(40, 110, 200));
        oldIcon?.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private static IntPtr _lastIconHandle = IntPtr.Zero;

    private static Icon CreateLetterIcon(string letter, Color bg)
    {
        using var bmp = new Bitmap(16, 16);
        using var g = Graphics.FromImage(bmp);
        g.Clear(bg);
        using var font = new Font("Segoe UI", 9, FontStyle.Bold, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(Color.White);
        var sz = g.MeasureString(letter, font);
        g.DrawString(letter, font, brush, (16 - sz.Width) / 2f, (16 - sz.Height) / 2f);
        IntPtr hIcon = bmp.GetHicon();
        Icon icon = (Icon)Icon.FromHandle(hIcon).Clone();
        DestroyIcon(hIcon);
        return icon;
    }

    private static bool IsLdPlayerForeground()
    {
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return false;
        if (hwnd == _lastHwnd) return _lastIsLdPlayer;

        _lastHwnd = hwnd;
        _lastIsLdPlayer = false;
        Engine.Reset();
        SwallowedKeys.Clear();

        try
        {
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid != 0)
            {
                using var proc = Process.GetProcessById((int)pid);
                string name = proc.ProcessName;
                _lastIsLdPlayer = name.Equals("dnplayer", StringComparison.OrdinalIgnoreCase);
            }
        }
        catch
        {
            _lastIsLdPlayer = false;
        }
        return _lastIsLdPlayer;
    }

    private static IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (wParam == (IntPtr)WM_LBUTTONDOWN || wParam == (IntPtr)WM_RBUTTONDOWN))
        {
            if (IsLdPlayerForeground())
            {
                Engine.Reset();
            }
        }
        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private static IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0)
        {
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        int msg = wParam.ToInt32();
        var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);

        if ((info.flags & LLKHF_INJECTED) != 0)
        {
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        // Toggle hotkey Alt + Z when LDPlayer is focused
        bool altDown = (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;
        if ((msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN) && altDown && info.vkCode == (uint)Keys.Z)
        {
            if (IsLdPlayerForeground())
            {
                _vietnameseEnabled = !_vietnameseEnabled;
                Engine.Reset();
                PostUpdateTrayUi();
                return (IntPtr)1;
            }
        }

        if (msg == WM_KEYUP || msg == WM_SYSKEYUP)
        {
            if (SwallowedKeys.Remove(info.vkCode))
            {
                return (IntPtr)1;
            }
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        if (msg != WM_KEYDOWN && msg != WM_SYSKEYDOWN)
        {
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        if (!_vietnameseEnabled || _conn == null || !_conn.IsConnected)
        {
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        if (!IsLdPlayerForeground())
        {
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        if (!_forceWhenNoEditor && !_conn.IsTextFieldActive)
        {
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        bool ctrlDown = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
        bool winDown = ((GetAsyncKeyState(VK_LWIN) & 0x8000) != 0) || ((GetAsyncKeyState(VK_RWIN) & 0x8000) != 0);
        if (ctrlDown && !altDown && !winDown && info.vkCode == (uint)Keys.V)
        {
            Engine.Reset();
            PostClipboardPaste();
            SwallowedKeys.Add(info.vkCode);
            return (IntPtr)1;
        }
        if (ctrlDown || altDown || winDown)
        {
            Engine.Reset();
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        uint vk = info.vkCode;

        if (vk == VK_BACK)
        {
            var (handled, delCount, commitText) = Engine.ProcessBackspace();
            if (handled)
            {
                _conn.SendCommit(delCount, commitText);
            }
            else
            {
                _conn.SendKey(ANDROID_KEYCODE_DEL);
            }
            SwallowedKeys.Add(vk);
            return (IntPtr)1;
        }

        if (vk == VK_RETURN)
        {
            Engine.Reset();
            _conn.SendKey(ANDROID_KEYCODE_ENTER);
            SwallowedKeys.Add(vk);
            return (IntPtr)1;
        }

        if (vk == VK_SPACE)
        {
            Engine.Reset();
            _conn.SendCommit(0, " ");
            SwallowedKeys.Add(vk);
            return (IntPtr)1;
        }

        // Letters A-Z -> Vietnamese Telex engine
        if (vk >= (uint)Keys.A && vk <= (uint)Keys.Z)
        {
            bool shiftDown = (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0;
            bool capsLock = (GetKeyState(VK_CAPITAL) & 1) != 0;
            bool upper = shiftDown ^ capsLock;
            char ch = (char)((upper ? 'A' : 'a') + (vk - (uint)Keys.A));

            var (delCount, commitText) = Engine.ProcessChar(ch);
            _conn.SendCommit(delCount, commitText);
            SwallowedKeys.Add(vk);
            return (IntPtr)1;
        }

        // Other printable characters (digits, punctuation, symbols) go through the same FIFO socket!
        if (vk != VK_SHIFT && vk != VK_CONTROL && vk != VK_MENU && vk != VK_CAPITAL &&
            vk != VK_TAB && vk != VK_ESCAPE && !(vk >= (uint)Keys.Prior && vk <= (uint)Keys.Down))
        {
            byte[] kbState = new byte[256];
            if ((GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0) kbState[VK_SHIFT] = 0x80;
            if ((GetKeyState(VK_CAPITAL) & 1) != 0) kbState[VK_CAPITAL] = 0x01;
            var sb = new StringBuilder(4);
            int rc = ToUnicode(vk, info.scanCode, kbState, sb, sb.Capacity, 0);
            if (rc > 0)
            {
                string s = sb.ToString(0, rc);
                if (!char.IsControl(s[0]))
                {
                    Engine.Reset();
                    _conn.SendCommit(0, s);
                    SwallowedKeys.Add(vk);
                    return (IntPtr)1;
                }
            }
        }

        // Navigation / Tab / Esc / Delete -> reset word buffer and let LDPlayer handle natively
        Engine.Reset();
        return CallNextHookEx(_kbHook, nCode, wParam, lParam);
    }
}
