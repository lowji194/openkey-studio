using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using OpenKeyStudio.Models;
using OpenKeyStudio.Services;

namespace OpenKeyStudio;

public partial class SpecialRulesWindow : Window
{
    private sealed class AppOptionItem
    {
        public string Exe { get; set; } = "";
        public string? FullPath { get; set; }
        public ImageSource? Icon { get; set; }
        public override string ToString() => Exe;
    }

    private string? _browsedExePath;

    private sealed class RuleRow
    {
        public string ProcessExe { get; set; } = "";
        public SpecialAppMode Mode { get; set; }
        public ImageSource? Icon { get; set; }
        public string ModeText => Mode switch
        {
            SpecialAppMode.ForceEnglish => "Cố định Tiếng Anh (EN)",
            SpecialAppMode.ForceVietnamese => "Cố định Tiếng Việt (VI)",
            SpecialAppMode.BypassHook => "Tự bỏ qua bộ gõ hoàn toàn",
            _ => ""
        };
    }

    private readonly App _app;

    public SpecialRulesWindow(App app)
    {
        _app = app;
        InitializeComponent();
        LoadRunningApps();
        RefreshList();
    }

    private void LoadRunningApps()
    {
        var pathByExe = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.MainWindowHandle == IntPtr.Zero) continue;
                string? fullPath = AppIconHelper.GetProcessExecutablePath(p);
                string name = Path.GetFileName(fullPath ?? (p.ProcessName + ".exe"));
                if (!string.IsNullOrEmpty(name) && !name.Equals("OpenKeyStudio.exe", StringComparison.OrdinalIgnoreCase))
                {
                    if (!string.IsNullOrEmpty(fullPath))
                    {
                        AppIconHelper.RegisterExePath(name, fullPath);
                        pathByExe[name] = fullPath;
                    }
                    else if (!pathByExe.ContainsKey(name))
                    {
                        pathByExe[name] = null;
                    }
                }
            }
            catch
            {
                try
                {
                    if (p.MainWindowHandle != IntPtr.Zero && !string.IsNullOrEmpty(p.ProcessName))
                    {
                        pathByExe.TryAdd(p.ProcessName + ".exe", null);
                    }
                }
                catch { }
            }
        }
        CboRunningApps.ItemsSource = pathByExe.Keys
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
            .Select(x => new AppOptionItem
            {
                Exe = x,
                FullPath = pathByExe[x],
                Icon = AppIconHelper.GetIconForExe(pathByExe[x] ?? x) ?? AppIconHelper.DefaultAppIcon
            })
            .ToList();
    }

    private void RefreshList()
    {
        LstRules.ItemsSource = _app.Config.SpecialRules
            .Select(r => new RuleRow
            {
                ProcessExe = r.ProcessExe,
                Mode = r.Mode,
                Icon = AppIconHelper.GetIconForExe(!string.IsNullOrEmpty(r.ExePath) ? r.ExePath : r.ProcessExe)
                       ?? AppIconHelper.DefaultAppIcon
            })
            .OrderBy(r => r.ProcessExe, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private void RefreshRunning_Click(object sender, RoutedEventArgs e)
    {
        LoadRunningApps();
        UpdateSelectedAppIcon(CboRunningApps.Text);
    }

    private void CboRunningApps_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (CboRunningApps.SelectedItem is AppOptionItem item)
        {
            ApplySelectedIcon(item.Icon);
        }
        else
        {
            UpdateSelectedAppIcon(CboRunningApps.Text);
        }
    }

    private void CboRunningApps_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        UpdateSelectedAppIcon(CboRunningApps.Text);
    }

    private void UpdateSelectedAppIcon(string? text)
    {
        if (CboRunningApps.SelectedItem is AppOptionItem selected &&
            selected.Exe.Equals(text?.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            ApplySelectedIcon(selected.Icon);
            return;
        }

        string raw = (text ?? "").Trim();
        if (string.IsNullOrEmpty(raw))
        {
            ApplySelectedIcon(null);
            return;
        }

        string exe = Path.GetFileName(raw);
        if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            exe += ".exe";
        }
        ApplySelectedIcon(AppIconHelper.GetIconForExe(exe));
    }

    private void ApplySelectedIcon(ImageSource? icon)
    {
        if (icon != null)
        {
            ImgSelectedAppIcon.Source = icon;
            ImgSelectedAppIcon.Visibility = Visibility.Visible;
            CboRunningApps.Padding = new Thickness(24, 0, 0, 0);
        }
        else
        {
            ImgSelectedAppIcon.Source = null;
            ImgSelectedAppIcon.Visibility = Visibility.Collapsed;
            CboRunningApps.Padding = new Thickness(0);
        }
    }

    private void BrowseExe_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Chương trình (*.exe)|*.exe|Tất cả (*.*)|*.*",
            Title = "Chọn chương trình"
        };
        if (dlg.ShowDialog(this) == true)
        {
            _browsedExePath = dlg.FileName;
            string exeName = Path.GetFileName(dlg.FileName);
            AppIconHelper.RegisterExePath(exeName, dlg.FileName);
            CboRunningApps.Text = exeName;
            UpdateSelectedAppIcon(exeName);
        }
    }

    private void AddRule_Click(object sender, RoutedEventArgs e)
    {
        string raw = CboRunningApps.Text.Trim();
        if (string.IsNullOrEmpty(raw)) return;
        string exe = Path.GetFileName(raw);
        if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            exe += ".exe";
        }

        string? matchedPath = (CboRunningApps.SelectedItem is AppOptionItem item && item.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase))
            ? item.FullPath
            : (!string.IsNullOrEmpty(_browsedExePath) && Path.GetFileName(_browsedExePath).Equals(exe, StringComparison.OrdinalIgnoreCase)
                ? _browsedExePath
                : null);

        var mode = (SpecialAppMode)Math.Clamp(CboFixedMode.SelectedIndex, 0, 2);
        var existing = _app.Config.SpecialRules.FirstOrDefault(r => r.ProcessExe.Equals(exe, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            existing.Mode = mode;
            if (!string.IsNullOrEmpty(matchedPath)) existing.ExePath = matchedPath;
        }
        else
        {
            _app.Config.SpecialRules.Add(new SpecialAppRule { ProcessExe = exe, ExePath = matchedPath, Mode = mode });
        }

        _app.Config.Save();
        _app.HookService.ReevaluateForegroundRules();
        RefreshList();
    }

    private void RemoveRule_Click(object sender, RoutedEventArgs e)
    {
        if (LstRules.SelectedItem is RuleRow row)
        {
            _app.Config.SpecialRules.RemoveAll(r => r.ProcessExe.Equals(row.ProcessExe, StringComparison.OrdinalIgnoreCase));
            _app.Config.Save();
            _app.HookService.ReevaluateForegroundRules();
            RefreshList();
        }
    }

    private void Header_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        for (var cur = e.OriginalSource as DependencyObject; cur != null; cur = System.Windows.Media.VisualTreeHelper.GetParent(cur))
        {
            if (cur is System.Windows.Controls.Primitives.ButtonBase) return;
        }
        DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
