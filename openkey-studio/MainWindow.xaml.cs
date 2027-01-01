using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using OpenKeyStudio.Models;
using OpenKeyStudio.Services;

namespace OpenKeyStudio;

public partial class MainWindow : Window
{
    private sealed class AppRuleRow
    {
        public string Exe { get; set; } = "";
        public string ModeLabel { get; set; } = "";
        public ImageSource? Icon { get; set; }
    }

    private readonly App _app;
    private bool _loading = true;
    private bool _donateQrLoaded = false;
    private CancellationTokenSource? _deviceFlowCts;
    private DeviceCodeInfo? _activeDeviceCode;
    private string _cloudActionState = "idle";
    private System.Windows.Threading.DispatcherTimer? _cloudResetTimer;

    public MainWindow(App app)
    {
        _app = app;
        InitializeComponent();
        _app.GitHubSync.StateChanged += () => Dispatcher.BeginInvoke(new Action(RefreshCloudSyncUi));
        _app.GitHubSync.ConfigRestored += () => Dispatcher.BeginInvoke(new Action(() =>
        {
            LoadFromConfig();
            RefreshMacroList();
            RefreshAppRulesList();
            RefreshLiveStatus();
            RefreshCloudSyncUi();
        }));
        LoadFromConfig();
        RefreshMacroList();
        RefreshAppRulesList();
        RefreshLiveStatus();
        RefreshCloudSyncUi();
    }

    private void LoadFromConfig()
    {
        _loading = true;
        var c = _app.Config;

        CboInputType.SelectedIndex = Math.Clamp(c.InputType, 0, 3);
        CboCodeTable.SelectedIndex = Math.Clamp(c.CodeTable, 0, 4);
        CboHotkey.SelectedIndex = Math.Clamp(c.SwitchHotkey, 0, 1);

        ChkSpecialRules.IsChecked = c.UseSpecialAppRules;

        ChkCheckSpelling.IsChecked = c.CheckSpelling;
        ChkRestoreWrong.IsChecked = c.RestoreIfWrongSpelling;
        ChkModernMark.IsChecked = c.UseModernOrthography;
        ChkFreeMark.IsChecked = c.FreeMark;
        ChkFixBrowser.IsChecked = c.FixRecommendBrowser;
        ChkRunStartup.IsChecked = c.RunWithWindows;
        ChkRunAsAdmin.IsChecked = c.RunAsAdmin;

        ChkUseMacro.IsChecked = c.UseMacro;

        ChkAutoCapSentence.IsChecked = c.AutoCapitalizeSentence;
        ChkDoubleSpacePeriod.IsChecked = c.DoubleSpaceToPeriod;
        ChkAutoFixSpelling.IsChecked = c.AutoFixSpelling;

        ChkLdEnabled.IsChecked = c.LdBridgeEnabled;
        ChkLdAutoDetect.IsChecked = c.LdAutoDetect;
        ChkLdPaste.IsChecked = c.LdInstantClipboardPaste;
        ChkLdForce.IsChecked = c.LdForceSocketMode;
        TxtAdbPath.Text = c.LdAdbPath;
        TxtLdSerial.Text = c.LdSerial;
        TxtLdPort.Text = c.LdPort.ToString();
        ChkCloudAutoSync.IsChecked = c.CloudAutoSyncEnabled;

        _loading = false;
    }

    private static string FormatFriendlyAppName(string exe) =>
        Services.EmulatorCatalog.GetFriendlyName(exe);

    public void RefreshLiveStatus()
    {
        var c = _app.Config;
        bool vn = c.VietnameseEnabled;
        bool bypassed = _app.HookService.IsCurrentAppBypassed;
        bool isAdmin = AdminHelper.IsElevated();
        BadgeAdmin.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;
        TxtAppSubtitle.Visibility = isAdmin ? Visibility.Collapsed : Visibility.Visible;

        string hk = c.SwitchHotkey == 0 ? "Ctrl+Shift" : "Alt+Z";
        TxtToggleLangLabel.Text = bypassed
            ? $"Bỏ qua ({hk})"
            : vn ? $"Tiếng Việt ({hk})" : $"Tiếng Anh ({hk})";
        BtnToggleLang.Background = new SolidColorBrush(bypassed
            ? Color.FromRgb(100, 116, 139)
            : (vn ? Color.FromRgb(225, 29, 72) : Color.FromRgb(11, 99, 206)));

        bool ldOn = c.LdBridgeEnabled;
        bool ldConn = _app.LdConn.IsConnected;
        bool ldActive = _app.LdConn.IsTextFieldActive;

        SidebarHalo.Visibility = (ldOn && ldConn && ldActive) ? Visibility.Visible : Visibility.Collapsed;
        SidebarHalo.Opacity = 1.0;

        LdDot.Fill = new SolidColorBrush(!ldOn
            ? Color.FromRgb(148, 163, 184)
            : !ldConn ? Color.FromRgb(217, 119, 6)
            : ldActive ? Color.FromRgb(5, 150, 105)
            : Color.FromRgb(14, 165, 233));

        string emuName = string.IsNullOrWhiteSpace(_app.LdConn.ActiveEmulatorName) ? "Giả lập" : _app.LdConn.ActiveEmulatorName;
        SidebarLdStatus.Text = !ldOn
            ? "Giả lập: Đã tắt"
            : !ldConn ? $"{emuName}: Chờ kết nối"
            : ldActive ? $"{emuName}: Đang nhận chữ"
            : $"{emuName}: Đã kết nối";

        string curExe = _app.HookService.CurrentAppExe;
        var curIcon = string.IsNullOrEmpty(curExe) ? null : Services.AppIconHelper.GetIconForExe(curExe);
        SidebarAppIcon.Source = curIcon;
        SidebarAppIcon.Visibility = curIcon != null ? Visibility.Visible : Visibility.Collapsed;
        SidebarAppText.Text = $"Ứng dụng: {FormatFriendlyAppName(curExe)}";

        TxtLdDetailStatus.Text = !ldOn
            ? "Chế độ tối ưu gõ cho giả lập đang tắt."
            : !ldConn
                ? $"Chưa kết nối tới {emuName}. Hãy mở giả lập (LDPlayer, Nox, MuMu, BlueStacks, MEmu) rồi bấm Quét giả lập hoặc Lưu & Kết nối lại."
                : ldActive
                    ? $"Đã kết nối {emuName} ({_app.LdConn.ActiveSerial}) và đang nhận khung nhập chữ."
                    : $"Đã kết nối {emuName} ({_app.LdConn.ActiveSerial}) và sẵn sàng khi bạn bấm vào khung nhập chữ.";

        RefreshAppRulesList();
        RefreshCloudSyncUi();
    }

    private void RefreshMacroList()
    {
        LstMacros.ItemsSource = null;
        LstMacros.ItemsSource = _app.Macros.ToList();
    }

    private void RefreshAppRulesList()
    {
        var specialRows = _app.Config.SpecialRules
            .OrderBy(r => r.ProcessExe, StringComparer.OrdinalIgnoreCase)
            .Select(r => new AppRuleRow
            {
                Exe = FormatFriendlyAppName(r.ProcessExe),
                Icon = Services.AppIconHelper.GetIconForExe(!string.IsNullOrEmpty(r.ExePath) ? r.ExePath : r.ProcessExe)
                       ?? Services.AppIconHelper.DefaultAppIcon,
                ModeLabel = r.Mode switch
                {
                    SpecialAppMode.ForceEnglish => "Cố định Tiếng Anh (EN)",
                    SpecialAppMode.ForceVietnamese => "Cố định Tiếng Việt (VI)",
                    SpecialAppMode.BypassHook => "Tự bỏ qua bộ gõ",
                    _ => ""
                }
            })
            .ToList();
        LstSpecialPreview.ItemsSource = specialRows;
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        PageGeneral.Visibility = NavGeneral.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageMacro.Visibility = NavMacro.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageApps.Visibility = NavApps.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageLdPlayer.Visibility = NavLdPlayer.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageCloudSync.Visibility = NavCloudSync.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageDonate.Visibility = NavDonate.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

        if (NavDonate.IsChecked == true && !_donateQrLoaded)
        {
            _donateQrLoaded = true;
            LoadDonateQrForPayload("25000|Moi coc ca phe", "25.000đ");
        }
    }

    private void GeneralOption_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsLoaded) return;
        var c = _app.Config;
        c.InputType = Math.Max(0, CboInputType.SelectedIndex);
        c.CodeTable = Math.Max(0, CboCodeTable.SelectedIndex);
        c.SwitchHotkey = Math.Max(0, CboHotkey.SelectedIndex);

        c.UseSpecialAppRules = ChkSpecialRules.IsChecked == true;

        c.CheckSpelling = ChkCheckSpelling.IsChecked == true;
        c.RestoreIfWrongSpelling = ChkRestoreWrong.IsChecked == true;
        c.UseModernOrthography = ChkModernMark.IsChecked == true;
        c.FreeMark = ChkFreeMark.IsChecked == true;
        c.AllowConsonantZFWJ = false;
        c.QuickTelex = false;
        c.QuickStartConsonant = false;
        c.QuickEndConsonant = false;
        c.FixRecommendBrowser = ChkFixBrowser.IsChecked == true;
        c.BeepOnSwitch = false;

        bool startup = ChkRunStartup.IsChecked == true;
        if (c.RunWithWindows != startup)
        {
            c.RunWithWindows = startup;
            _app.ApplyRunWithWindows(startup, c.RunAsAdmin);
        }

        c.UseMacro = ChkUseMacro.IsChecked == true;
        c.UseMacroInEnglishMode = true;
        c.AutoCapsMacro = false;

        c.AutoCapitalizeSentence = ChkAutoCapSentence.IsChecked == true;
        c.DoubleSpaceToPeriod = ChkDoubleSpacePeriod.IsChecked == true;
        c.AutoFixSpelling = ChkAutoFixSpelling.IsChecked == true;

        _app.HookService.SyncEngineConfig();
        c.Save();
        _app.HookService.ReevaluateForegroundRules();
        _app.UpdateTrayUi();
        RefreshLiveStatus();
    }

    private void RunAsAdmin_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsLoaded) return;
        var c = _app.Config;
        bool enable = ChkRunAsAdmin.IsChecked == true;
        if (c.RunAsAdmin == enable) return;

        c.RunAsAdmin = enable;
        c.Save();

        if (enable)
        {
            if (AdminHelper.IsElevated())
            {
                _app.ApplyRunWithWindows(c.RunWithWindows, true);
                return;
            }

            bool restartNow = GlassDialogWindow.ShowConfirm(
                this,
                "Chạy với quyền quản trị",
                "Bạn có muốn khởi động lại OpenKey Studio ngay với quyền quản trị để gõ tiếng Việt ổn định trong game và ứng dụng đang chạy quyền Admin?",
                yesText: "Khởi động lại ngay",
                noText: "Để lần sau");

            if (restartNow)
            {
                var res = _app.RequestRestartAsAdmin(showWindowOnStart: true);
                if (!res.Started)
                {
                    c.RunAsAdmin = false;
                    c.Save();
                    _loading = true;
                    ChkRunAsAdmin.IsChecked = false;
                    _loading = false;
                    _app.ApplyRunWithWindows(c.RunWithWindows, false);
                    GlassDialogWindow.ShowWarning(
                        this,
                        "Chưa cấp quyền quản trị",
                        res.Cancelled
                            ? "Bạn đã hủy cấp quyền quản trị. Ứng dụng sẽ tiếp tục chạy ở chế độ thông thường."
                            : res.ErrorMessage);
                }
                return;
            }

            _app.ApplyRunWithWindows(c.RunWithWindows, true);
        }
        else
        {
            bool startupOk = _app.ApplyRunWithWindows(c.RunWithWindows, false);
            if (AdminHelper.IsElevated())
            {
                GlassDialogWindow.ShowInfo(
                    this,
                    "Đã tắt chế độ quản trị",
                    "Cài đặt đã được lưu. Lần mở tiếp theo ứng dụng sẽ chạy ở chế độ thông thường.");
            }
            else if (c.RunWithWindows && !startupOk)
            {
                GlassDialogWindow.ShowWarning(
                    this,
                    "Cần cập nhật khởi động",
                    "Cài đặt đã lưu nhưng chưa cập nhật được mục khởi động cùng Windows trước đó. Hãy mở bằng quyền quản trị một lần để hoàn tất.");
            }
        }
    }

    private void LdOption_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsLoaded) return;
        var c = _app.Config;
        c.LdBridgeEnabled = ChkLdEnabled.IsChecked == true;
        c.LdAutoDetect = ChkLdAutoDetect.IsChecked == true;
        c.LdInstantClipboardPaste = ChkLdPaste.IsChecked == true;
        c.LdForceSocketMode = ChkLdForce.IsChecked == true;

        c.Save();
        _app.LdConn.UpdateTarget(c.LdAdbPath, c.LdSerial, c.LdPort, c.LdBridgeEnabled, c.LdAutoDetect);
        RefreshLiveStatus();
        _app.UpdateTrayUi();
    }

    private void OpenSpecialRules_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SpecialRulesWindow(_app) { Owner = this };
        dlg.ShowDialog();
        RefreshAppRulesList();
        RefreshLiveStatus();
        _app.UpdateTrayUi();
    }

    private void SaveLdConfig_Click(object sender, RoutedEventArgs e)
    {
        var c = _app.Config;
        c.LdAutoDetect = ChkLdAutoDetect.IsChecked == true;
        c.LdAdbPath = TxtAdbPath.Text.Trim();
        c.LdSerial = TxtLdSerial.Text.Trim();
        if (int.TryParse(TxtLdPort.Text.Trim(), out int port) && port > 0 && port < 65536)
        {
            c.LdPort = port;
        }
        c.Save();
        _app.LdConn.UpdateTarget(c.LdAdbPath, c.LdSerial, c.LdPort, c.LdBridgeEnabled, c.LdAutoDetect);
        _app.LdConn.RequestReconnect();
        RefreshLiveStatus();
    }

    private void ScanEmulatorDevices_Click(object sender, RoutedEventArgs e)
    {
        var (devices, adbPath, emuName) = _app.LdConn.ScanDevices();
        if (!string.IsNullOrEmpty(adbPath))
        {
            TxtAdbPath.Text = adbPath;
            _app.Config.LdAdbPath = adbPath;
        }
        if (devices.Count > 0)
        {
            TxtLdSerial.Text = devices[0];
            _app.Config.LdSerial = devices[0];
            TxtInstallImeStatus.Text = $"Tìm thấy {emuName}: {string.Join(", ", devices)}";
            TxtInstallImeStatus.Foreground = new SolidColorBrush(Color.FromRgb(4, 120, 87));
        }
        else
        {
            TxtInstallImeStatus.Text = "Chưa tìm thấy giả lập đang chạy (hãy bật giả lập & ADB).";
            TxtInstallImeStatus.Foreground = new SolidColorBrush(Color.FromRgb(185, 28, 28));
        }
        _app.Config.Save();
        _app.LdConn.UpdateTarget(_app.Config.LdAdbPath, _app.Config.LdSerial, _app.Config.LdPort, _app.Config.LdBridgeEnabled, _app.Config.LdAutoDetect);
        _app.LdConn.RequestReconnect();
    }

    private async void InstallIme_Click(object sender, RoutedEventArgs e)
    {
        BtnInstallIme.IsEnabled = false;
        IconInstallIme.Visibility = Visibility.Collapsed;
        SpinInstallIme.Visibility = Visibility.Visible;
        TxtInstallImeBtn.Text = "Đang cài đặt...";
        TxtInstallImeStatus.Text = "Đang cài đặt bàn phím vào giả lập...";
        TxtInstallImeStatus.Foreground = new SolidColorBrush(Color.FromRgb(29, 78, 216));

        var (ok, msg) = await _app.LdConn.InstallAndEnableImeAsync(TxtAdbPath.Text.Trim(), TxtLdSerial.Text.Trim());
        TxtInstallImeStatus.Text = msg;
        TxtInstallImeStatus.Foreground = new SolidColorBrush(ok
            ? Color.FromRgb(4, 120, 87)
            : Color.FromRgb(185, 28, 28));
        SpinInstallIme.Visibility = Visibility.Collapsed;
        IconInstallIme.Visibility = Visibility.Visible;
        TxtInstallImeBtn.Text = "Cài & Bật bàn phím vào giả lập";
        BtnInstallIme.IsEnabled = true;
        RefreshLiveStatus();
    }

    private void AddMacro_Click(object sender, RoutedEventArgs e)
    {
        string k = TxtMacroKey.Text.Trim();
        string v = TxtMacroVal.Text;
        if (string.IsNullOrEmpty(k) || string.IsNullOrEmpty(v)) return;

        int added;
        lock (Services.NativeEngine.SyncLock)
        {
            added = Services.NativeEngine.ok_macro_add(k, v);
        }
        if (added != 0)
        {
            var existing = _app.Macros.FirstOrDefault(m => m.Key == k);
            if (existing != null) existing.Value = v;
            else _app.Macros.Add(new MacroItem { Key = k, Value = v });

            _app.SaveMacrosToDisk();
            RefreshMacroList();
            TxtMacroKey.Clear();
            TxtMacroVal.Clear();
        }
    }

    private void DeleteMacro_Click(object sender, RoutedEventArgs e)
    {
        if (LstMacros.SelectedItem is MacroItem item)
        {
            lock (Services.NativeEngine.SyncLock)
            {
                Services.NativeEngine.ok_macro_delete(item.Key);
            }
            _app.Macros.Remove(item);
            _app.SaveMacrosToDisk();
            RefreshMacroList();
        }
    }

    private void RemoveSpecialRule_Click(object sender, RoutedEventArgs e)
    {
        if (LstSpecialPreview.SelectedItem is AppRuleRow row)
        {
            _app.Config.SpecialRules.RemoveAll(r =>
                FormatFriendlyAppName(r.ProcessExe).Equals(row.Exe, StringComparison.OrdinalIgnoreCase));
            _app.Config.Save();
            _app.HookService.ReevaluateForegroundRules();
            RefreshAppRulesList();
            RefreshLiveStatus();
        }
    }

    private void BtnToggleLang_Click(object sender, RoutedEventArgs e)
    {
        _app.HookService.ToggleLanguage();
    }

    private void OpenSetupGuide_Click(object sender, RoutedEventArgs e)
    {
        _app.ShowSetupGuide();
    }

    private void LangBadge_Click(object sender, MouseButtonEventArgs e)
    {
        _app.HookService.ToggleLanguage();
    }

    private void ShellContentGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width <= 0 || e.NewSize.Height <= 0) return;
        ShellContentGrid.Clip = new RectangleGeometry(
            new Rect(0, 0, e.NewSize.Width, e.NewSize.Height), 18.7, 18.7);
    }

    private void Header_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        // Never start DragMove when clicking on a button inside the titlebar
        for (var cur = e.OriginalSource as DependencyObject; cur != null; cur = VisualTreeHelper.GetParent(cur))
        {
            if (cur is System.Windows.Controls.Primitives.ButtonBase) return;
        }
        DragMove();
    }

    private void MinimizeBtn_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void HideToTray_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        _app.ScheduleTrimMemory();
    }

    private void ExitApp_Click(object sender, RoutedEventArgs e)
    {
        _app.ShutdownApp();
    }

    private const string DonateAccountNumber = "0963159294";
    private static readonly System.Net.Http.HttpClient DonateHttp = new() { Timeout = TimeSpan.FromSeconds(5) };

    private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        e.Cancel = true;
        Hide();
        _app.ScheduleTrimMemory();
    }

    private void DonateTier_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        if (sender is System.Windows.Controls.RadioButton rb && rb.CommandParameter is string payload)
        {
            LoadDonateQrForPayload(payload, rb.Tag?.ToString() ?? "");
        }
    }

    private async void LoadDonateQrForPayload(string payload, string priceLabel)
    {
        string[] parts = payload.Split('|');
        string amount = parts.Length > 0 ? parts[0] : "";
        string memo = parts.Length > 1 ? parts[1] : "Ung ho OpenKey Studio";

        TxtDonateMemo.Text = string.IsNullOrEmpty(amount)
            ? $"Tuỳ ý · {memo}"
            : $"{priceLabel} · {memo}";

        try
        {
            string url = $"https://theloi.io.vn/api/tools/vietqr?bank=970415&account={DonateAccountNumber}&name=NGUYEN+THE+LOI&style=theloi&dot=rounded&eye=rounded&eyedot=dots&frame=qr&logo=1&format=png&memo={Uri.EscapeDataString(memo)}";
            if (!string.IsNullOrEmpty(amount))
            {
                url += $"&amount={amount}";
            }
            byte[] png = await DonateHttp.GetByteArrayAsync(url);
            using var ms = new MemoryStream(png);
            var bmp = new System.Windows.Media.Imaging.BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            ImgDonateQr.Source = bmp;
        }
        catch
        {
            // Keep bundled offline QR if offline
        }
    }

    private void CopyDonateStk_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Windows.Clipboard.SetText(DonateAccountNumber);
            TxtCopyDonateStk.Text = "Đã sao chép STK!";
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            t.Tick += (_, _) => { TxtCopyDonateStk.Text = "Sao chép STK"; t.Stop(); };
            t.Start();
        }
        catch { }
    }

    private void RefreshCloudSyncUi()
    {
        var sync = _app.GitHubSync;
        bool signedIn = sync.IsSignedIn;
        bool busy = sync.IsBusy || _cloudActionState is "upload" or "download" or "signin";

        PanelCloudLoggedOut.Visibility = signedIn ? Visibility.Collapsed : Visibility.Visible;
        PanelCloudLoggedIn.Visibility = signedIn ? Visibility.Visible : Visibility.Collapsed;

        CloudStatusDot.Fill = new SolidColorBrush(!signedIn
            ? Color.FromRgb(148, 163, 184)
            : busy ? Color.FromRgb(245, 158, 11) : Color.FromRgb(5, 150, 105));

        TxtCloudStatus.Text = sync.StatusMessage;
        TxtCloudSummary.Text = $"Dữ liệu đồng bộ: Cài đặt bộ gõ · {_app.Config.SpecialRules.Count} ứng dụng ngoại lệ · {_app.Macros.Count} từ gõ tắt";

        bool signingIn = _cloudActionState == "signin";
        BtnCloudSignIn.IsEnabled = !signingIn;
        IconCloudSignIn.Visibility = signingIn ? Visibility.Collapsed : Visibility.Visible;
        SpinCloudSignIn.Visibility = signingIn ? Visibility.Visible : Visibility.Collapsed;
        if (!signingIn) TxtCloudSignInBtn.Text = "Đăng nhập GitHub";

        if (signedIn)
        {
            TxtCloudUsername.Text = $"@{sync.Username}";
            TxtCloudLastSync.Text = _app.Config.CloudLastSyncUtc.HasValue
                ? $"Cập nhật: {_app.Config.CloudLastSyncUtc.Value.ToLocalTime():HH:mm:ss dd/MM/yyyy}"
                : "Chưa tải bản sao lưu lên";
            BtnCloudUploadNow.IsEnabled = !busy;
            BtnCloudDownloadNow.IsEnabled = !busy;
            BtnCloudOpenGist.IsEnabled = !string.IsNullOrWhiteSpace(_app.Config.CloudGistId);

            bool uploading = _cloudActionState == "upload";
            bool downloading = _cloudActionState == "download";

            IconCloudUpload.Visibility = uploading ? Visibility.Collapsed : Visibility.Visible;
            SpinCloudUpload.Visibility = uploading ? Visibility.Visible : Visibility.Collapsed;
            if (uploading) TxtCloudUploadBtn.Text = "Đang đồng bộ...";
            else if (_cloudActionState == "uploaded") TxtCloudUploadBtn.Text = "Đã đồng bộ ✓";
            else TxtCloudUploadBtn.Text = "Đồng bộ lên GitHub ngay";

            IconCloudDownload.Visibility = downloading ? Visibility.Collapsed : Visibility.Visible;
            SpinCloudDownload.Visibility = downloading ? Visibility.Visible : Visibility.Collapsed;
            if (downloading) TxtCloudDownloadBtn.Text = "Đang tải về...";
            else if (_cloudActionState == "downloaded") TxtCloudDownloadBtn.Text = "Đã tải về ✓";
            else TxtCloudDownloadBtn.Text = "Tải về từ GitHub";
        }
    }

    private void ShowCloudFeedback(string message, bool isSuccess)
    {
        BorderCloudFeedback.Visibility = Visibility.Visible;
        BorderCloudFeedback.Background = new SolidColorBrush(isSuccess
            ? Color.FromRgb(236, 253, 245)
            : Color.FromRgb(254, 242, 242));
        BorderCloudFeedback.BorderBrush = new SolidColorBrush(isSuccess
            ? Color.FromRgb(167, 243, 208)
            : Color.FromRgb(254, 202, 202));
        TxtCloudFeedback.Foreground = new SolidColorBrush(isSuccess
            ? Color.FromRgb(4, 120, 87)
            : Color.FromRgb(185, 28, 28));
        TxtCloudFeedback.Text = message;
    }

    private void ScheduleButtonLabelReset()
    {
        _cloudResetTimer?.Stop();
        _cloudResetTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2.2) };
        _cloudResetTimer.Tick += (_, _) =>
        {
            _cloudResetTimer?.Stop();
            if (_cloudActionState is "uploaded" or "downloaded")
            {
                _cloudActionState = "idle";
                RefreshCloudSyncUi();
            }
        };
        _cloudResetTimer.Start();
    }

    private async void CloudSignIn_Click(object sender, RoutedEventArgs e)
    {
        _cloudActionState = "signin";
        TxtCloudSignInBtn.Text = "Đang lấy mã...";
        RefreshCloudSyncUi();
        _deviceFlowCts?.Cancel();
        _deviceFlowCts?.Dispose();
        _deviceFlowCts = new CancellationTokenSource();

        try
        {
            TxtCloudStatus.Text = "Đang khởi tạo mã xác thực GitHub...";
            var codeInfo = await _app.GitHubSync.StartDeviceFlowAsync(_deviceFlowCts.Token);
            if (codeInfo == null)
            {
                _cloudActionState = "idle";
                RefreshCloudSyncUi();
                return;
            }

            _activeDeviceCode = codeInfo;
            TxtDeviceUserCode.Text = codeInfo.UserCode;
            TxtDeviceWaiting.Text = "Đang chờ bạn xác nhận trên trình duyệt...";
            TxtCloudSignInBtn.Text = "Đang chờ xác nhận...";
            PanelDeviceCode.Visibility = Visibility.Visible;

            try { System.Windows.Clipboard.SetText(codeInfo.UserCode); } catch { }
            OpenExternalHttpsUrl(codeInfo.VerificationUri);

            var result = await _app.GitHubSync.PollDeviceFlowAsync(codeInfo, _deviceFlowCts.Token);
            PanelDeviceCode.Visibility = Visibility.Collapsed;
            _activeDeviceCode = null;

            if (!result.Success)
            {
                _cloudActionState = "idle";
                TxtCloudStatus.Text = result.Message;
                return;
            }

            if (result.RemoteGist != null)
            {
                bool restoreFromRemote = GlassDialogWindow.ShowConfirm(
                    this,
                    "Tìm thấy bản đồng bộ trên GitHub",
                    $"Đã kết nối tài khoản GitHub @{_app.GitHubSync.Username}!\n\n" +
                    $"Tìm thấy bản đồng bộ sẵn có trên GitHub (cập nhật lúc {result.RemoteGist.UpdatedAtUtc.ToLocalTime():HH:mm dd/MM/yyyy}).\n" +
                    "Bạn có muốn tải toàn bộ cài đặt, danh sách ngoại lệ ứng dụng và nội dung gõ tắt về máy này không?",
                    yesText: "Tải từ GitHub về",
                    noText: "Giữ máy này & đẩy lên");

                if (restoreFromRemote)
                {
                    _cloudActionState = "download";
                    RefreshCloudSyncUi();
                    var dlRes = await _app.GitHubSync.DownloadAndApplyAsync(result.RemoteGist.GistId);
                    _cloudActionState = dlRes.Success ? "downloaded" : "idle";
                    ShowCloudFeedback(dlRes.Message, dlRes.Success);
                }
                else
                {
                    _cloudActionState = "upload";
                    RefreshCloudSyncUi();
                    var upRes = await _app.GitHubSync.UploadAsync(force: true);
                    _cloudActionState = upRes.Success ? "uploaded" : "idle";
                    ShowCloudFeedback(upRes.Message, upRes.Success);
                }
                ScheduleButtonLabelReset();
            }
            else
            {
                _cloudActionState = "upload";
                RefreshCloudSyncUi();
                var upRes = await _app.GitHubSync.UploadAsync(force: true);
                _cloudActionState = upRes.Success ? "uploaded" : "idle";
                ShowCloudFeedback(upRes.Message, upRes.Success);
                ScheduleButtonLabelReset();
            }
        }
        catch (OperationCanceledException)
        {
            _cloudActionState = "idle";
            PanelDeviceCode.Visibility = Visibility.Collapsed;
            TxtCloudStatus.Text = "Đã hủy đăng nhập GitHub.";
        }
        catch
        {
            _cloudActionState = "idle";
            PanelDeviceCode.Visibility = Visibility.Collapsed;
            TxtCloudStatus.Text = "Không thể kết nối GitHub.";
        }
        finally
        {
            if (_cloudActionState == "signin") _cloudActionState = "idle";
            RefreshCloudSyncUi();
        }
    }

    private void CloudCopyDeviceCode_Click(object sender, RoutedEventArgs e)
    {
        if (_activeDeviceCode == null) return;
        try
        {
            System.Windows.Clipboard.SetText(_activeDeviceCode.UserCode);
            TxtDeviceWaiting.Text = $"Đã sao chép mã {_activeDeviceCode.UserCode}. Hãy dán vào trình duyệt và bấm Authorize.";
        }
        catch { }
    }

    private void CloudOpenDeviceUrl_Click(object sender, RoutedEventArgs e)
    {
        OpenExternalHttpsUrl(_activeDeviceCode?.VerificationUri ?? "https://github.com/login/device");
    }

    private void CloudCancelSignIn_Click(object sender, RoutedEventArgs e)
    {
        try { _deviceFlowCts?.Cancel(); } catch { }
        _cloudActionState = "idle";
        PanelDeviceCode.Visibility = Visibility.Collapsed;
        RefreshCloudSyncUi();
    }

    private void CloudSignOut_Click(object sender, RoutedEventArgs e)
    {
        _app.GitHubSync.SignOut();
        _cloudActionState = "idle";
        BorderCloudFeedback.Visibility = Visibility.Collapsed;
        RefreshCloudSyncUi();
    }

    private void CloudAutoSync_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsLoaded) return;
        _app.Config.CloudAutoSyncEnabled = ChkCloudAutoSync.IsChecked == true;
        _app.Config.Save(markLocalChange: false);
        if (_app.Config.CloudAutoSyncEnabled && _app.GitHubSync.IsSignedIn)
        {
            _app.GitHubSync.ScheduleAutoUpload();
        }
    }

    private async void CloudUploadNow_Click(object sender, RoutedEventArgs e)
    {
        _cloudActionState = "upload";
        BorderCloudFeedback.Visibility = Visibility.Collapsed;
        RefreshCloudSyncUi();

        var res = await _app.GitHubSync.UploadAsync(force: true);
        _cloudActionState = res.Success ? "uploaded" : "idle";
        RefreshCloudSyncUi();
        ShowCloudFeedback(res.Message, res.Success);
        ScheduleButtonLabelReset();

        if (!res.Success)
        {
            GlassDialogWindow.ShowWarning(this, "Đồng bộ GitHub", res.Message);
        }
    }

    private async void CloudDownloadNow_Click(object sender, RoutedEventArgs e)
    {
        bool confirm = GlassDialogWindow.ShowConfirm(
            this,
            "Khôi phục từ GitHub",
            "Tải cấu hình, danh sách ứng dụng ngoại lệ và từ gõ tắt từ GitHub sẽ ghi đè cài đặt hiện tại trên máy này.\nBạn có muốn tiếp tục?",
            yesText: "Tải về ngay",
            noText: "Hủy bỏ");
        if (!confirm) return;

        _cloudActionState = "download";
        BorderCloudFeedback.Visibility = Visibility.Collapsed;
        RefreshCloudSyncUi();

        var res = await _app.GitHubSync.DownloadAndApplyAsync();
        _cloudActionState = res.Success ? "downloaded" : "idle";
        RefreshCloudSyncUi();
        ShowCloudFeedback(res.Message, res.Success);
        ScheduleButtonLabelReset();

        if (res.Success)
        {
            GlassDialogWindow.ShowSuccess(this, "Khôi phục từ GitHub", res.Message);
        }
        else
        {
            GlassDialogWindow.ShowWarning(this, "Khôi phục từ GitHub", res.Message);
        }
    }

    private void CloudOpenGist_Click(object sender, RoutedEventArgs e)
    {
        string gid = _app.Config.CloudGistId;
        if (string.IsNullOrWhiteSpace(gid)) return;
        OpenExternalHttpsUrl($"https://gist.github.com/{gid}");
    }

    private static void OpenExternalHttpsUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return;
        try
        {
            Process.Start(new ProcessStartInfo { FileName = uri.ToString(), UseShellExecute = true });
        }
        catch { }
    }
}
