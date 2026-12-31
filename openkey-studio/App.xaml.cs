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

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessWorkingSetSize(IntPtr proc, IntPtr min, IntPtr max);

    private int _trimPending = 0;

    private Mutex? _singleInstanceMutex;
    private bool _ownsMutex;
    private Forms.NotifyIcon? _trayIcon;
    private Forms.ToolStripMenuItem? _langMenuItem;
    private Forms.ToolStripMenuItem? _ldStatusMenuItem;
    private Forms.ToolStripMenuItem? _adminMenuItem;

    public AppConfig Config { get; private set; } = null!;
    public LdConnection LdConn { get; private set; } = null!;
    public KeyboardHookService HookService { get; private set; } = null!;
    public GitHubSyncService GitHubSync { get; private set; } = null!;
    public List<MacroItem> Macros { get; } = new();
    private MainWindow? _mainWindow;
    private volatile bool _shuttingDown = false;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        bool startMinimized = Array.Exists(e.Args, a => a.Equals(AdminHelper.ArgMinimized, StringComparison.OrdinalIgnoreCase));
        bool noElevate = Array.Exists(e.Args, a => a.Equals(AdminHelper.ArgNoElevate, StringComparison.OrdinalIgnoreCase));
        bool showWindow = Array.Exists(e.Args, a => a.Equals(AdminHelper.ArgShowWindow, StringComparison.OrdinalIgnoreCase));
        int? waitPid = AdminHelper.ParseWaitPid(e.Args);

        if (waitPid.HasValue)
        {
            AdminHelper.WaitForProcessExit(waitPid.Value, timeoutMs: 5000);
        }

        if (!AcquireSingleInstanceMutex(retryForRestart: waitPid.HasValue))
        {
            GlassDialogWindow.ShowInfo(null, "OpenKey Studio", "OpenKey Studio đang chạy ở khay hệ thống (góc dưới bên phải Taskbar).");
            Shutdown();
            return;
        }

        Config = AppConfig.Load();

        if (Config.RunAsAdmin && !AdminHelper.IsElevated() && !noElevate)
        {
            ReleaseSingleInstanceMutex();
            var elevateResult = AdminHelper.TryRestartElevated(
                minimized: startMinimized,
                showWindowOnStart: showWindow || (!startMinimized && !Config.FirstRunCompleted));
            if (elevateResult.Started)
            {
                Shutdown();
                return;
            }
            if (!AcquireSingleInstanceMutex(retryForRestart: false))
            {
                Shutdown();
                return;
            }
        }

        try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.High; } catch { }

        var syncCtx = new System.Windows.Threading.DispatcherSynchronizationContext(Current.Dispatcher);
        SynchronizationContext.SetSynchronizationContext(syncCtx);

        LdConn = new LdConnection(Config.LdAdbPath, Config.LdSerial, Config.LdPort, Config.LdAutoDetect);
        LdConn.StatusChanged += () =>
        {
            if (_shuttingDown) return;
            syncCtx.Post(_ =>
            {
                if (_shuttingDown) return;
                UpdateTrayUi();
                _mainWindow?.RefreshLiveStatus();
            }, null);
        };

        HookService = new KeyboardHookService(Config, LdConn, syncCtx);
        HookService.StateChanged += () =>
        {
            if (_shuttingDown) return;
            UpdateTrayUi();
            _mainWindow?.RefreshLiveStatus();
        };

        SetupTray();
        HookService.Start();
        LoadMacrosFromDisk();
        GitHubSync = new GitHubSyncService(this);
        Config.Saved += markChange => { if (markChange) GitHubSync.ScheduleAutoUpload(); };
        LdConn.UpdateTarget(Config.LdAdbPath, Config.LdSerial, Config.LdPort, Config.LdBridgeEnabled, Config.LdAutoDetect);
        LdConn.Start();

        // Warm up 6,605-syllable autocorrect dictionary off the UI thread
        System.Threading.Tasks.Task.Run(() => VietnameseAutoCorrect.TryFixWord("a"));
        _ = GitHubSync.AutoSyncOnStartupAsync();

        ApplyRunWithWindows(Config.RunWithWindows, Config.RunAsAdmin);

        if (!Config.FirstRunCompleted && !startMinimized)
        {
            ShowMainWindow();
            Config.FirstRunCompleted = true;
            Config.Save(markLocalChange: false);
            ShowSetupGuide();
        }
        else if (showWindow)
        {
            ShowMainWindow();
        }
        else if (startMinimized)
        {
            ScheduleTrimMemory(4000);
        }
    }

    public void ScheduleTrimMemory(int delayMs = 800)
    {
        if (Interlocked.CompareExchange(ref _trimPending, 1, 0) != 0) return;
        System.Threading.Tasks.Task.Run(async () =>
        {
            try
            {
                await System.Threading.Tasks.Task.Delay(delayMs);
                if (_shuttingDown) return;
                bool windowVisible = false;
                try
                {
                    if (_mainWindow != null)
                    {
                        Current.Dispatcher.Invoke(() => { windowVisible = _mainWindow.IsVisible; });
                    }
                }
                catch { }
                if (windowVisible || _shuttingDown) return;
                GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
                GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                using var proc = Process.GetCurrentProcess();
                SetProcessWorkingSetSize(proc.Handle, (IntPtr)(-1), (IntPtr)(-1));
            }
            catch { }
            finally
            {
                Interlocked.Exchange(ref _trimPending, 0);
            }
        });
    }

    public void ShowSetupGuide()
    {
        var guide = new SetupGuideWindow(this);
        if (_mainWindow != null && _mainWindow.IsVisible)
        {
            guide.Owner = _mainWindow;
        }
        guide.ShowDialog();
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
        lock (NativeEngine.SyncLock)
        {
            NativeEngine.ok_macro_clear();
        }
        if (!File.Exists(AppConfig.MacroPath)) return;

        try
        {
            string[] lines = File.ReadAllLines(AppConfig.MacroPath);
            lock (NativeEngine.SyncLock)
            {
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
        }
        catch { }
    }

    public void SaveMacrosToDisk()
    {
        try
        {
            Directory.CreateDirectory(AppConfig.AppDataDir);
            lock (NativeEngine.SyncLock)
            {
                NativeEngine.ok_macro_save_file(AppConfig.MacroPath);
            }
            GitHubSync?.ScheduleAutoUpload();
        }
        catch { }
    }

    private bool AcquireSingleInstanceMutex(bool retryForRestart)
    {
        int maxAttempts = retryForRestart ? 20 : 1;
        for (int attempt = 0; attempt < maxAttempts; attempt++)
        {
            var mutex = new Mutex(true, MutexName, out bool createdNew);
            if (createdNew)
            {
                _singleInstanceMutex = mutex;
                _ownsMutex = true;
                return true;
            }
            mutex.Dispose();
            if (attempt + 1 < maxAttempts) Thread.Sleep(150);
        }
        return false;
    }

    private void ReleaseSingleInstanceMutex()
    {
        if (_singleInstanceMutex == null) return;
        if (_ownsMutex)
        {
            try { _singleInstanceMutex.ReleaseMutex(); } catch { }
            _ownsMutex = false;
        }
        try { _singleInstanceMutex.Dispose(); } catch { }
        _singleInstanceMutex = null;
    }

    public (bool Started, bool Cancelled, string ErrorMessage) RequestRestartAsAdmin(bool showWindowOnStart)
    {
        var result = AdminHelper.TryRestartElevated(
            minimized: !showWindowOnStart,
            showWindowOnStart: showWindowOnStart);
        if (result.Started)
        {
            ShutdownApp();
        }
        return result;
    }

    public bool ApplyRunWithWindows(bool enable, bool? runAsAdminOverride = null)
    {
        bool useAdmin = runAsAdminOverride ?? Config.RunAsAdmin;
        string exePath = AdminHelper.GetCurrentExePath();

        if (enable && useAdmin)
        {
            if (AdminHelper.IsElevated() && !string.IsNullOrEmpty(exePath) && AdminHelper.CreateOrUpdateStartupTask(exePath))
            {
                DeleteRegistryRunEntry();
                return true;
            }
            // Fallback to normal startup entry so the app launches and elevates on logon
            bool regFallback = SetRegistryRunEntry(exePath);
            return !AdminHelper.IsElevated() && regFallback;
        }

        if (enable)
        {
            bool taskRemoved = AdminHelper.DeleteStartupTask();
            bool regSet = SetRegistryRunEntry(exePath);
            return taskRemoved && regSet;
        }

        bool delReg = DeleteRegistryRunEntry();
        bool delTask = AdminHelper.DeleteStartupTask();
        return delReg && delTask;
    }

    private static bool SetRegistryRunEntry(string exePath)
    {
        try
        {
            if (string.IsNullOrEmpty(exePath)) return false;
            using var key = Registry.CurrentUser.OpenSubKey(RunRegKey, writable: true);
            if (key == null) return false;
            key.SetValue(RunValueName, $"\"{exePath}\" {AdminHelper.ArgMinimized}");
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool DeleteRegistryRunEntry()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegKey, writable: true);
            key?.DeleteValue(RunValueName, throwOnMissingValue: false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void SetupTray()
    {
        var menu = new Forms.ContextMenuStrip();
        _ldStatusMenuItem = new Forms.ToolStripMenuItem("LDPlayer: Chưa kết nối") { Enabled = false };
        _langMenuItem = new Forms.ToolStripMenuItem("Chế độ Tiếng Việt", null, (_, _) =>
        {
            HookService.ToggleLanguage();
        });
        _adminMenuItem = new Forms.ToolStripMenuItem(
            AdminHelper.IsElevated() ? "Đang chạy quyền quản trị (Admin)" : "Chạy với quyền quản trị (Admin)",
            null,
            (_, _) => Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (AdminHelper.IsElevated()) return;
                RequestRestartAsAdmin(showWindowOnStart: false);
            })))
        {
            Checked = AdminHelper.IsElevated(),
            Enabled = !AdminHelper.IsElevated()
        };
        var openItem = new Forms.ToolStripMenuItem("Mở OpenKey Studio", null, (_, _) => Current.Dispatcher.BeginInvoke(new Action(ShowMainWindow)));
        var guideItem = new Forms.ToolStripMenuItem("Hướng dẫn cài đặt...", null, (_, _) => Current.Dispatcher.BeginInvoke(new Action(ShowSetupGuide)));
        var exitItem = new Forms.ToolStripMenuItem("Thoát hoàn toàn", null, (_, _) => Current.Dispatcher.BeginInvoke(new Action(ShutdownApp)));

        menu.Items.Add(_ldStatusMenuItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(_langMenuItem);
        menu.Items.Add(_adminMenuItem);
        menu.Items.Add(openItem);
        menu.Items.Add(guideItem);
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
        if (_shuttingDown || _trayIcon == null || _langMenuItem == null || _ldStatusMenuItem == null) return;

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
        string adminTag = AdminHelper.IsElevated() ? " · Admin" : "";
        string trayText = $"OpenKey Studio [{modeTag}{adminTag}] - {ldText}";
        _trayIcon.Text = trayText.Length > 63 ? trayText.Substring(0, 63) : trayText;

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
        if (_shuttingDown) return;
        _shuttingDown = true;

        try { Config.Save(markLocalChange: false); } catch { }
        try { GitHubSync?.Dispose(); } catch { }
        try { HookService?.Dispose(); } catch { }
        try { LdConn?.Dispose(); } catch { }
        if (_trayIcon != null)
        {
            try { _trayIcon.Visible = false; } catch { }
        }
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _shuttingDown = true;
        if (_trayIcon != null)
        {
            try { _trayIcon.ContextMenuStrip?.Dispose(); } catch { }
            try { _trayIcon.Dispose(); } catch { }
            _trayIcon = null;
        }
        ReleaseSingleInstanceMutex();
        base.OnExit(e);
    }
}
