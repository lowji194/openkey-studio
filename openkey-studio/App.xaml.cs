using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using Microsoft.Win32;
using OpenKeyStudio.Models;
using OpenKeyStudio.Services;
using Forms = System.Windows.Forms;

namespace OpenKeyStudio;

public partial class App : System.Windows.Application
{
    private const string MutexName = "OpenKeyStudio_SingleInstance_Mutex";
    private const string RunRegKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "OpenKeyStudio";

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private Mutex? _singleInstanceMutex;
    private Forms.NotifyIcon? _trayIcon;
    private Forms.ToolStripMenuItem? _langMenuItem;
    private Forms.ToolStripMenuItem? _ldStatusMenuItem;
    private System.Threading.Timer? _cloudSyncTimer;
    private SynchronizationContext? _uiSync;
    private DateTime _lastSyncUtc = DateTime.MinValue;

    public AppConfig Config { get; private set; } = null!;
    public LdConnection LdConn { get; private set; } = null!;
    public KeyboardHookService HookService { get; private set; } = null!;
    public List<MacroItem> Macros { get; } = new();
    public DateTime? LastAutoSyncLocalTime { get; private set; }
    private MainWindow? _mainWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            System.Windows.MessageBox.Show("OpenKey Studio đang chạy ở khay hệ thống.", "OpenKey Studio",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        var syncCtx = new Forms.WindowsFormsSynchronizationContext();
        _uiSync = syncCtx;
        SynchronizationContext.SetSynchronizationContext(syncCtx);

        // If running on a fresh machine that has an existing cloud backup, restore automatically
        CloudBackupService.TryAutoRestoreOnFreshMachine();

        Config = AppConfig.Load();
        CloudBackupService.EnsureFolderConfigured(Config);

        LdConn = new LdConnection(Config.LdAdbPath, Config.LdSerial, Config.LdPort, Config.LdAutoDetect);
        LdConn.StatusChanged += () =>
        {
            syncCtx.Post(_ =>
            {
                UpdateTrayUi();
                _mainWindow?.RefreshLiveStatus();
            }, null);
        };

        HookService = new KeyboardHookService(Config, LdConn, syncCtx);
        HookService.StateChanged += () =>
        {
            UpdateTrayUi();
            _mainWindow?.RefreshLiveStatus();
        };

        SetupTray();
        HookService.Start();
        LoadMacrosFromDisk();
        LdConn.UpdateTarget(Config.LdAdbPath, Config.LdSerial, Config.LdPort, Config.LdBridgeEnabled, Config.LdAutoDetect);
        LdConn.Start();

        // Initial automatic cloud backup/sync & 30s background check for updates from other PCs
        RunAutoSyncTick(isStartup: true);
        _cloudSyncTimer = new System.Threading.Timer(_ => RunAutoSyncTick(isStartup: false), null, 30_000, 30_000);

        ApplyRunWithWindows(Config.RunWithWindows);

        bool startMinimized = Array.Exists(e.Args, a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        if (!startMinimized)
        {
            ShowMainWindow();
        }
    }

    public void ShowMainWindow()
    {
        if (_mainWindow == null)
        {
            _mainWindow = new MainWindow(this);
        }
        _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized)
        {
            _mainWindow.WindowState = WindowState.Normal;
        }
        _mainWindow.Activate();
        _mainWindow.RefreshLiveStatus();
    }

    public void LoadMacrosFromDisk()
    {
        Macros.Clear();
        NativeEngine.ok_macro_clear();
        if (!File.Exists(AppConfig.MacroPath)) return;

        try
        {
            string[] lines = File.ReadAllLines(AppConfig.MacroPath);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith(";")) continue;
                int sep = line.IndexOf(':');
                if (sep <= 0) continue;
                string k = line.Substring(0, sep);
                string v = line.Substring(sep + 1);
                if (NativeEngine.ok_macro_add(k, v) != 0)
                {
                    Macros.Add(new MacroItem { Key = k, Value = v });
                }
            }
        }
        catch { }
    }

    public void SaveMacrosToDisk()
    {
        try
        {
            Directory.CreateDirectory(AppConfig.AppDataDir);
            NativeEngine.ok_macro_save_file(AppConfig.MacroPath);
            SyncCloudBackupIfEnabled();
        }
        catch { }
    }

    public void SyncCloudBackupIfEnabled()
    {
        if (!Config.CloudSyncEnabled) return;
        CloudBackupService.EnsureFolderConfigured(Config);
        DateTime? pushed = CloudBackupService.PushToFolder(Config.SyncFolderPath, Config, Macros.Count);
        if (pushed.HasValue)
        {
            _lastSyncUtc = pushed.Value;
            LastAutoSyncLocalTime = pushed.Value.ToLocalTime();
            _uiSync?.Post(_ => _mainWindow?.RefreshSyncStatusUi(), null);
        }
    }

    public bool SyncNowTwoWay()
    {
        CloudBackupService.EnsureFolderConfigured(Config);
        if (CloudBackupService.PullIfNewerFromOtherMachine(Config.SyncFolderPath, _lastSyncUtc, out DateTime remoteUtc))
        {
            _lastSyncUtc = remoteUtc;
            LastAutoSyncLocalTime = remoteUtc.ToLocalTime();
            ReloadAllFromDisk();
            _uiSync?.Post(_ => _mainWindow?.RefreshAllAfterSync(), null);
            return true;
        }

        if (!File.Exists(AppConfig.ConfigPath)) Config.Save();
        if (!File.Exists(AppConfig.MacroPath)) SaveMacrosToDisk();
        SyncCloudBackupIfEnabled();
        return false;
    }

    private void RunAutoSyncTick(bool isStartup)
    {
        if (!Config.CloudSyncEnabled || string.IsNullOrWhiteSpace(Config.SyncFolderPath)) return;

        try
        {
            if (CloudBackupService.PullIfNewerFromOtherMachine(Config.SyncFolderPath, _lastSyncUtc, out DateTime remoteUtc))
            {
                _lastSyncUtc = remoteUtc;
                LastAutoSyncLocalTime = remoteUtc.ToLocalTime();
                _uiSync?.Post(_ =>
                {
                    ReloadAllFromDisk();
                    _mainWindow?.RefreshAllAfterSync();
                }, null);
                return;
            }

            if (isStartup)
            {
                if (!File.Exists(AppConfig.ConfigPath)) Config.Save();
                var meta = CloudBackupService.TryReadMeta(Config.SyncFolderPath);
                if (meta == null)
                {
                    SyncCloudBackupIfEnabled();
                }
                else
                {
                    LastAutoSyncLocalTime = meta.UpdatedUtc.ToLocalTime();
                    _uiSync?.Post(_ => _mainWindow?.RefreshSyncStatusUi(), null);
                }
            }
        }
        catch { }
    }

    public void ReloadAllFromDisk()
    {
        var reloaded = AppConfig.Load();
        // Copy reloaded settings onto the active Config instance
        Config.VietnameseEnabled = reloaded.VietnameseEnabled;
        Config.InputType = reloaded.InputType;
        Config.CodeTable = reloaded.CodeTable;
        Config.SwitchHotkey = reloaded.SwitchHotkey;
        Config.CheckSpelling = reloaded.CheckSpelling;
        Config.RestoreIfWrongSpelling = reloaded.RestoreIfWrongSpelling;
        Config.UseModernOrthography = reloaded.UseModernOrthography;
        Config.FreeMark = reloaded.FreeMark;
        Config.FixRecommendBrowser = reloaded.FixRecommendBrowser;
        Config.RunWithWindows = reloaded.RunWithWindows;
        Config.UseSpecialAppRules = reloaded.UseSpecialAppRules;
        Config.SpecialRules = reloaded.SpecialRules;
        Config.UseMacro = reloaded.UseMacro;
        Config.AutoCapitalizeSentence = reloaded.AutoCapitalizeSentence;
        Config.DoubleSpaceToPeriod = reloaded.DoubleSpaceToPeriod;
        Config.AutoFixSpelling = reloaded.AutoFixSpelling;
        Config.LdBridgeEnabled = reloaded.LdBridgeEnabled;
        Config.LdAutoDetect = reloaded.LdAutoDetect;
        Config.LdInstantClipboardPaste = reloaded.LdInstantClipboardPaste;
        Config.LdForceSocketMode = reloaded.LdForceSocketMode;
        Config.LdAdbPath = reloaded.LdAdbPath;
        Config.LdSerial = reloaded.LdSerial;
        Config.LdPort = reloaded.LdPort;
        Config.CloudSyncEnabled = reloaded.CloudSyncEnabled;
        Config.SyncFolderPath = reloaded.SyncFolderPath;

        LoadMacrosFromDisk();
        HookService.SyncEngineConfig();
        HookService.ReevaluateForegroundRules();
        ApplyRunWithWindows(Config.RunWithWindows);
        LdConn.UpdateTarget(Config.LdAdbPath, Config.LdSerial, Config.LdPort, Config.LdBridgeEnabled, Config.LdAutoDetect);
        UpdateTrayUi();
    }

    public void ApplyRunWithWindows(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegKey, writable: true);
            if (key == null) return;
            if (enable)
            {
                string exePath = Process.GetCurrentProcess().MainModule?.FileName ?? "";
                if (!string.IsNullOrEmpty(exePath))
                {
                    key.SetValue(RunValueName, $"\"{exePath}\" --minimized");
                }
            }
            else
            {
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
            }
        }
        catch { }
    }

    private void SetupTray()
    {
        var menu = new Forms.ContextMenuStrip();
        _ldStatusMenuItem = new Forms.ToolStripMenuItem("LDPlayer: Chưa kết nối") { Enabled = false };
        _langMenuItem = new Forms.ToolStripMenuItem("Chế độ Tiếng Việt", null, (_, _) =>
        {
            HookService.ToggleLanguage();
        });
        var openItem = new Forms.ToolStripMenuItem("Mở OpenKey Studio", null, (_, _) => ShowMainWindow());
        var exitItem = new Forms.ToolStripMenuItem("Thoát hoàn toàn", null, (_, _) => ShutdownApp());

        menu.Items.Add(_ldStatusMenuItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(_langMenuItem);
        menu.Items.Add(openItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(exitItem);

        _trayIcon = new Forms.NotifyIcon
        {
            Visible = true,
            ContextMenuStrip = menu
        };
        _trayIcon.MouseClick += (_, ev) =>
        {
            if (ev.Button == Forms.MouseButtons.Left)
            {
                HookService.ToggleLanguage();
            }
        };
        _trayIcon.DoubleClick += (_, _) => ShowMainWindow();
        UpdateTrayUi();
    }

    public void UpdateTrayUi()
    {
        if (_trayIcon == null || _langMenuItem == null || _ldStatusMenuItem == null) return;

        bool vn = Config.VietnameseEnabled;
        bool bypassed = HookService.IsCurrentAppBypassed;
        bool ldOn = Config.LdBridgeEnabled;
        bool ldConn = LdConn.IsConnected;
        bool ldActive = LdConn.IsTextFieldActive;

        _langMenuItem.Checked = vn;
        string emuLabel = string.IsNullOrWhiteSpace(LdConn.ActiveEmulatorName) ? "Giả lập" : LdConn.ActiveEmulatorName;
        string ldText = !ldOn
            ? "Giả lập: Đã tắt"
            : !ldConn ? $"{emuLabel}: Chưa kết nối"
            : ldActive ? $"{emuLabel}: Đang nhận ô nhập"
            : $"{emuLabel}: Đã kết nối (chờ ô nhập)";
        _ldStatusMenuItem.Text = ldText;

        string modeTag = bypassed ? "BYPASS" : (vn ? "V" : "E");
        _trayIcon.Text = $"OpenKey Studio [{modeTag}] - {ldText}";

        var old = _trayIcon.Icon;
        _trayIcon.Icon = CreateOpenKeyHaloIcon(
            bypassed ? "—" : (vn ? "V" : "E"),
            vn,
            bypassed,
            ldOn && ldConn,
            ldOn && ldConn && ldActive);
        old?.Dispose();
    }

    public static Icon CreateOpenKeyHaloIcon(string letter, bool isVn, bool bypassed, bool ldConnected, bool ldInputActive)
    {
        const int size = 32;
        using var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);

        // 1. Show luminous emerald halo ONLY when LDPlayer is actively receiving an input box.
        // When idle/not focused on an LDPlayer input box, keep the clean default V/E icon without any thin ring.
        if (ldInputActive)
        {
            using var auraPath = new GraphicsPath();
            auraPath.AddEllipse(0, 0, size, size);
            using var pgb = new PathGradientBrush(auraPath)
            {
                CenterColor = Color.FromArgb(255, 52, 211, 153),
                SurroundColors = new[] { Color.FromArgb(40, 16, 185, 129) }
            };
            g.FillEllipse(pgb, 0, 0, size, size);

            using var badgeBrush = new SolidBrush(Color.FromArgb(245, 5, 150, 105));
            g.FillEllipse(badgeBrush, 2f, 2f, size - 4f, size - 4f);
            using var rimPen = new Pen(Color.FromArgb(255, 167, 243, 208), 2.0f);
            g.DrawEllipse(rimPen, 2f, 2f, size - 4f, size - 4f);
        }

        // 2. Measure actual glyph ink bounds and scale up to fill nearly the full tray slot (like EVKey)
        using var glyphPath = new GraphicsPath();
        using var ff = new FontFamily("Segoe UI");
        glyphPath.AddString(letter, ff, (int)System.Drawing.FontStyle.Bold, 48f, new PointF(0, 0), StringFormat.GenericDefault);
        var bounds = glyphPath.GetBounds();
        if (bounds.Width > 0 && bounds.Height > 0)
        {
            float targetH = ldInputActive ? 21f : 26f;
            float targetW = ldInputActive ? 20f : 25f;
            float scale = Math.Min(targetW / bounds.Width, targetH / bounds.Height);
            float tx = (size - bounds.Width * scale) / 2f - bounds.X * scale;
            float ty = (size - bounds.Height * scale) / 2f - bounds.Y * scale;

            using var m = new Matrix();
            m.Translate(tx, ty);
            m.Scale(scale, scale);
            glyphPath.Transform(m);
        }

        // EVKey-style vivid thick outline + crisp white center (or emerald glow outline when LD active)
        Color outlineColor = bypassed
            ? Color.FromArgb(230, 100, 116, 139)
            : ldInputActive
                ? Color.FromArgb(255, 6, 95, 70)
                : (isVn ? Color.FromArgb(255, 225, 29, 116) : Color.FromArgb(255, 11, 99, 206));

        using (var outlinePen = new Pen(outlineColor, ldInputActive ? 3.8f : 4.6f) { LineJoin = LineJoin.Round })
        {
            g.DrawPath(outlinePen, glyphPath);
        }
        using (var fillBrush = new SolidBrush(bypassed ? Color.FromArgb(230, 226, 232, 240) : Color.White))
        {
            g.FillPath(fillBrush, glyphPath);
        }

        IntPtr hIcon = bmp.GetHicon();
        Icon cloned = (Icon)Icon.FromHandle(hIcon).Clone();
        DestroyIcon(hIcon);
        return cloned;
    }

    public void ShutdownApp()
    {
        _cloudSyncTimer?.Dispose();
        Config.Save();
        SyncCloudBackupIfEnabled();
        HookService.Dispose();
        LdConn.Dispose();
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        Shutdown();
    }
}
