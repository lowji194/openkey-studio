using System;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace LdVnBridge;

public sealed class LdConnection : IDisposable
{
    public const int DefaultPort = 28991;
    private readonly string _adbPath;
    private readonly string _serial;
    private readonly int _port;

    private readonly object _sendLock = new();
    private TcpClient? _client;
    private StreamWriter? _writer;
    private Thread? _workerThread;
    private volatile bool _running = true;

    public volatile bool IsConnected;
    public volatile bool IsTextFieldActive;
    public event Action? StatusChanged;

    public LdConnection(string adbPath = "adb", string serial = "emulator-5554", int port = DefaultPort)
    {
        _adbPath = adbPath;
        _serial = serial;
        _port = port;
    }

    public void Start()
    {
        _workerThread = new Thread(ConnectionLoop)
        {
            IsBackground = true,
            Name = "LdVnAdbSocket"
        };
        _workerThread.Start();
    }

    public void SendCommit(int delCount, string text)
    {
        string b64 = string.IsNullOrEmpty(text)
            ? ""
            : Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
        SendRawLine($"C\t{delCount}\t{b64}");
    }

    public void SendKey(int androidKeyCode)
    {
        SendRawLine($"K\t{androidKeyCode}");
    }

    private void SendRawLine(string line)
    {
        lock (_sendLock)
        {
            if (_writer == null) return;
            try
            {
                _writer.Write(line);
                _writer.Write('\n');
                _writer.Flush();
            }
            catch
            {
                DisconnectLocked();
            }
        }
    }

    private void ConnectionLoop()
    {
        while (_running)
        {
            try
            {
                EnsureAdbForwardAndIme();

                var client = new TcpClient();
                client.NoDelay = true;
                client.Connect("127.0.0.1", _port);

                var stream = client.GetStream();
                var reader = new StreamReader(stream, Encoding.UTF8);
                var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = false };

                lock (_sendLock)
                {
                    _client = client;
                    _writer = writer;
                }

                IsConnected = true;
                SendRawLine("P");
                StatusChanged?.Invoke();

                string? line;
                while (_running && (line = reader.ReadLine()) != null)
                {
                    if (line.StartsWith("S\t") || line.StartsWith("OK\t"))
                    {
                        bool active = line.EndsWith("\t1");
                        if (IsTextFieldActive != active)
                        {
                            IsTextFieldActive = active;
                            StatusChanged?.Invoke();
                        }
                    }
                }
            }
            catch
            {
                // Reconnect silently on transient ADB/emulator restarts
            }
            finally
            {
                bool changed = IsConnected || IsTextFieldActive;
                IsConnected = false;
                IsTextFieldActive = false;
                lock (_sendLock)
                {
                    DisconnectLocked();
                }
                if (changed) StatusChanged?.Invoke();
            }

            Thread.Sleep(1500);
        }
    }

    private void EnsureAdbForwardAndIme()
    {
        if (!File.Exists(_adbPath)) return;
        RunAdb($"-s {_serial} forward tcp:{_port} tcp:{DefaultPort}");
        RunAdb($"-s {_serial} shell \"ime enable com.ldvn.ime/.LdVnImeService >/dev/null 2>&1; ime set com.ldvn.ime/.LdVnImeService >/dev/null 2>&1\"");
    }

    private void RunAdb(string args)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = _adbPath,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi);
            p?.WaitForExit(3000);
        }
        catch
        {
        }
    }

    private void DisconnectLocked()
    {
        try { _writer?.Dispose(); } catch { }
        try { _client?.Close(); } catch { }
        _writer = null;
        _client = null;
    }

    public void Dispose()
    {
        _running = false;
        lock (_sendLock)
        {
            DisconnectLocked();
        }
    }
}
