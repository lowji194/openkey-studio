using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace OpenKeyStudio.Services;

public sealed class LdConnection : IDisposable
{
    private const string ImeComponent = "com.ldvn.ime/.LdVnImeService";

    private string _configuredAdbPath;
    private string _configuredSerial;
    private int _port;
    private bool _autoDetect;
    private string? _preferredEmulatorExe;

    private string _activeAdbPath;
    private string _activeSerial;
    private string _activeEmulatorName = "Giả lập";

    private readonly object _sendLock = new();
    private readonly ConcurrentQueue<string> _sendQueue = new();
    private readonly AutoResetEvent _sendSignal = new(false);
    private TcpClient? _client;
    private StreamWriter? _writer;
    private Thread? _workerThread;
    private Thread? _senderThread;
    private volatile bool _running = true;
    private volatile bool _enabled = true;
    private volatile bool _reconnectRequested = false;

    public volatile bool IsConnected;
    public volatile bool IsTextFieldActive;
    public string ActiveEmulatorName => _activeEmulatorName;
    public string ActiveSerial => _activeSerial;
    public string ActiveAdbPath => _activeAdbPath;
    public event Action? StatusChanged;

    public LdConnection(string adbPath, string serial, int port, bool autoDetect = true)
    {
        _configuredAdbPath = adbPath;
        _configuredSerial = serial;
        _port = port;
        _autoDetect = autoDetect;
        _activeAdbPath = adbPath;
        _activeSerial = serial;
    }

    public void UpdateTarget(string adbPath, string serial, int port, bool enabled, bool autoDetect = true)
    {
        bool changed = _configuredAdbPath != adbPath || _configuredSerial != serial
            || _port != port || _enabled != enabled || _autoDetect != autoDetect;
        _configuredAdbPath = adbPath;
        _configuredSerial = serial;
        _port = port;
        _enabled = enabled;
        _autoDetect = autoDetect;
        if (!autoDetect)
        {
            _activeAdbPath = adbPath;
            _activeSerial = serial;
        }
        if (changed)
        {
            RequestReconnect();
        }
    }

    public void SetPreferredEmulator(string? exeName)
    {
        if (string.IsNullOrWhiteSpace(exeName)) return;
        var profile = EmulatorCatalog.FindProfileByExe(exeName);
        if (profile == null) return;

        bool changed = !string.Equals(_preferredEmulatorExe, exeName, StringComparison.OrdinalIgnoreCase);
        _preferredEmulatorExe = exeName;
        if (_autoDetect && changed && _activeEmulatorName != profile.DisplayName)
        {
            _activeEmulatorName = profile.DisplayName;
            RequestReconnect();
        }
    }

    public void RequestReconnect()
    {
        _reconnectRequested = true;
        lock (_sendLock)
        {
            DisconnectLocked();
        }
    }

    public void Start()
    {
        _senderThread = new Thread(SendLoop)
        {
            IsBackground = true,
            Name = "OpenKeyStudioEmulatorSender",
            Priority = ThreadPriority.AboveNormal
        };
        _senderThread.Start();

        _workerThread = new Thread(ConnectionLoop)
        {
            IsBackground = true,
            Name = "OpenKeyStudioEmulatorSocket"
        };
        _workerThread.Start();
    }

    public void SendCommit(int delCount, string text)
    {
        string b64 = string.IsNullOrEmpty(text)
            ? ""
            : Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
        EnqueueLine($"C\t{delCount}\t{b64}");
    }

    public void SendKey(int androidKeyCode)
    {
        EnqueueLine($"K\t{androidKeyCode}");
    }

    private void EnqueueLine(string line)
    {
        if (!_running || !IsConnected) return;
        // Keep queue bounded so hook thread never stalls or leaks memory
        if (_sendQueue.Count > 256)
        {
            while (_sendQueue.Count > 128 && _sendQueue.TryDequeue(out _)) { }
        }
        _sendQueue.Enqueue(line);
        _sendSignal.Set();
    }

    private void SendLoop()
    {
        while (_running)
        {
            _sendSignal.WaitOne(250);
            while (_running && _sendQueue.TryDequeue(out string? line))
            {
                SendRawLine(line);
            }
        }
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
            _reconnectRequested = false;
            if (!_enabled)
            {
                if (IsConnected || IsTextFieldActive)
                {
                    IsConnected = false;
                    IsTextFieldActive = false;
                    StatusChanged?.Invoke();
                }
                Thread.Sleep(500);
                continue;
            }

            // Do not spawn adb.exe processes when AutoDetect is on and no emulator is open
            if (_autoDetect)
            {
                var emu = EmulatorCatalog.FindRunningEmulator(_preferredEmulatorExe);
                if (emu.ExePath == null)
                {
                    if (IsConnected || IsTextFieldActive)
                    {
                        IsConnected = false;
                        IsTextFieldActive = false;
                        StatusChanged?.Invoke();
                    }
                    Thread.Sleep(3000);
                    continue;
                }
            }

            try
            {
                if (!EnsureAdbForwardAndIme())
                {
                    Thread.Sleep(3000);
                    continue;
                }

                var client = new TcpClient();
                client.NoDelay = true;
                client.SendTimeout = 100;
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
                EnqueueLine("P");
                StatusChanged?.Invoke();

                string? line;
                while (_running && !_reconnectRequested && (line = reader.ReadLine()) != null)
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

    private (string adbPath, string serial, string emulatorName, List<string> onlineDevices) ResolveTarget()
    {
        string adb = _configuredAdbPath;
        string serial = _configuredSerial;
        string emuName = "Giả lập";

        var running = EmulatorCatalog.FindRunningEmulator(_preferredEmulatorExe);
        if (running.Profile != null)
        {
            emuName = running.Profile.DisplayName;
        }

        if (_autoDetect)
        {
            if (!string.IsNullOrEmpty(running.AdbPath) && File.Exists(running.AdbPath))
            {
                adb = running.AdbPath;
            }
        }

        if (string.IsNullOrEmpty(adb) || !File.Exists(adb))
        {
            return (adb, serial, emuName, new List<string>());
        }

        List<string> devices = ListOnlineDevices(adb);
        if (_autoDetect && devices.Count == 0 && running.Profile != null && running.Profile.DefaultConnectHosts.Length > 0)
        {
            foreach (string endpoint in running.Profile.DefaultConnectHosts)
            {
                RunAdbCapture(adb, $"connect {endpoint}", 2000);
            }
            devices = ListOnlineDevices(adb);
        }

        if (devices.Count > 0)
        {
            if (_autoDetect && (string.IsNullOrWhiteSpace(serial) || !devices.Contains(serial, StringComparer.OrdinalIgnoreCase)))
            {
                serial = devices[0];
            }
        }
        else if (_autoDetect)
        {
            serial = "";
        }

        _activeAdbPath = adb;
        _activeSerial = serial;
        _activeEmulatorName = emuName;
        return (adb, serial, emuName, devices);
    }

    public (List<string> Devices, string AdbPath, string EmulatorName) ScanDevices()
    {
        var res = ResolveTarget();
        return (res.onlineDevices, res.adbPath, res.emulatorName);
    }

    private static string? EnsureExtractedApk()
    {
        try
        {
            string dst = Path.Combine(Models.AppConfig.AppDataDir, "LdVnIme.apk");
            Directory.CreateDirectory(Models.AppConfig.AppDataDir);
            var asm = typeof(LdConnection).Assembly;
            string? resName = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith("LdVnIme.apk", StringComparison.OrdinalIgnoreCase));
            if (resName != null)
            {
                using Stream? src = asm.GetManifestResourceStream(resName);
                if (src != null)
                {
                    using var fs = new FileStream(dst, FileMode.Create, FileAccess.Write, FileShare.Read);
                    src.CopyTo(fs);
                    return dst;
                }
            }
            string fallback = Path.Combine(AppContext.BaseDirectory, "Assets", "LdVnIme.apk");
            return File.Exists(fallback) ? fallback : null;
        }
        catch
        {
            return null;
        }
    }

    public Task<(bool Ok, string Message)> InstallAndEnableImeAsync(string? overrideAdb = null, string? overrideSerial = null)
    {
        return Task.Run(() =>
        {
            string? apkPath = EnsureExtractedApk();
            if (string.IsNullOrEmpty(apkPath) || !File.Exists(apkPath))
            {
                return (false, "Không tìm thấy gói bàn phím đi kèm ứng dụng.");
            }

            var target = ResolveTarget();
            string adb = !string.IsNullOrWhiteSpace(overrideAdb) && File.Exists(overrideAdb) ? overrideAdb : target.adbPath;
            string serial = !string.IsNullOrWhiteSpace(overrideSerial) ? overrideSerial : target.serial;

            if (string.IsNullOrEmpty(adb) || !File.Exists(adb))
            {
                return (false, "Chưa tìm thấy công cụ kết nối của giả lập. Hãy mở giả lập trước hoặc chọn đường dẫn.");
            }

            if (string.IsNullOrEmpty(serial))
            {
                return (false, "Chưa phát hiện giả lập nào đang chạy (hãy bật ADB Debugging trong cài đặt giả lập nếu dùng BlueStacks).");
            }

            var (okInstall, outInstall) = RunAdbCapture(adb, $"-s {serial} install -r \"{apkPath}\"", 15000);
            if (!okInstall && !outInstall.Contains("Success", StringComparison.OrdinalIgnoreCase))
            {
                return (false, $"Cài đặt bàn phím vào {serial} thất bại. Hãy chắc chắn giả lập đã khởi động xong và bật ADB.");
            }

            RunAdbCapture(adb, $"-s {serial} shell \"ime enable {ImeComponent}; ime set {ImeComponent}\"", 4000);
            RunAdbCapture(adb, $"-s {serial} forward tcp:{_port} tcp:28991", 3000);
            RequestReconnect();
            return (true, $"Đã cài đặt và bật bàn phím tiếng Việt cho {target.emulatorName} ({serial}).");
        });
    }

    private bool EnsureAdbForwardAndIme()
    {
        var target = ResolveTarget();
        if (string.IsNullOrEmpty(target.adbPath) || !File.Exists(target.adbPath)
            || string.IsNullOrEmpty(target.serial) || target.onlineDevices.Count == 0)
        {
            return false;
        }
        if (!target.onlineDevices.Contains(target.serial, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }
        RunAdbCapture(target.adbPath, $"-s {target.serial} forward tcp:{_port} tcp:28991", 3000);
        RunAdbCapture(target.adbPath, $"-s {target.serial} shell \"ime enable {ImeComponent} >/dev/null 2>&1; ime set {ImeComponent} >/dev/null 2>&1\"", 3000);
        return true;
    }

    private static List<string> ListOnlineDevices(string adbPath)
    {
        var list = new List<string>();
        var (_, output) = RunAdbCapture(adbPath, "devices", 3000);
        if (string.IsNullOrEmpty(output)) return list;

        foreach (string rawLine in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim();
            if (line.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase)) continue;
            string[] cols = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (cols.Length >= 2 && cols[1].Equals("device", StringComparison.OrdinalIgnoreCase))
            {
                list.Add(cols[0]);
            }
        }
        return list;
    }

    private static (bool Ok, string Output) RunAdbCapture(string adbPath, string args, int timeoutMs)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = adbPath,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi);
            if (p == null) return (false, "");
            string stdout = p.StandardOutput.ReadToEnd();
            string stderr = p.StandardError.ReadToEnd();
            p.WaitForExit(timeoutMs);
            return (p.ExitCode == 0, stdout + "\n" + stderr);
        }
        catch
        {
            return (false, "");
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
        try { _sendSignal.Set(); } catch { }
        lock (_sendLock)
        {
            DisconnectLocked();
        }
    }
}
