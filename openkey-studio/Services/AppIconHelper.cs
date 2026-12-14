using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using OpenKeyStudio.Models;

namespace OpenKeyStudio.Services;

public static class AppIconHelper
{
    private static readonly ConcurrentDictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly string IconCacheDir = Path.Combine(AppConfig.AppDataDir, "icons");
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref int lpdwSize);

    public static string? GetProcessExecutablePath(Process proc)
    {
        try
        {
            IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)proc.Id);
            if (hProc != IntPtr.Zero)
            {
                try
                {
                    var sb = new StringBuilder(1024);
                    int size = sb.Capacity;
                    if (QueryFullProcessImageName(hProc, 0, sb, ref size) && size > 0)
                    {
                        return sb.ToString(0, size);
                    }
                }
                finally
                {
                    CloseHandle(hProc);
                }
            }
        }
        catch { }

        try
        {
            return proc.MainModule?.FileName;
        }
        catch
        {
            return null;
        }
    }

    public static ImageSource? GetIconForExe(string exeNameOrPath)
    {
        if (string.IsNullOrWhiteSpace(exeNameOrPath)) return null;
        string key = Path.GetFileName(exeNameOrPath);
        if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;

        // 1. Try persistent PNG cache on disk first (works even if game/app is currently closed)
        BitmapSource? diskImg = LoadIconFromDiskCache(key);
        if (diskImg != null)
        {
            Cache[key] = diskImg;
            return diskImg;
        }

        // 2. Locate actual executable (direct path -> running processes via LimitedQuery -> Registry App Paths -> MuiCache)
        BitmapSource? img = null;
        try
        {
            string? fullPath = File.Exists(exeNameOrPath)
                ? exeNameOrPath
                : (FindRunningExePath(key) ?? TryFindExeInRegistryAppPaths(key) ?? TryFindExeInMuiCache(key));
            if (!string.IsNullOrEmpty(fullPath) && File.Exists(fullPath))
            {
                img = ExtractAndSaveIcon(key, fullPath);
            }
        }
        catch { }

        if (img != null)
        {
            Cache[key] = img;
        }
        return img;
    }

    public static void RegisterExePath(string exeName, string? fullPath)
    {
        if (string.IsNullOrWhiteSpace(exeName) || string.IsNullOrWhiteSpace(fullPath)) return;
        string key = Path.GetFileName(exeName);
        if (Cache.TryGetValue(key, out var existing) && existing != null && File.Exists(GetDiskCachePath(key)))
        {
            return;
        }

        try
        {
            if (File.Exists(fullPath))
            {
                BitmapSource? img = ExtractAndSaveIcon(key, fullPath);
                if (img != null) Cache[key] = img;
            }
        }
        catch { }
    }

    private static BitmapSource? ExtractAndSaveIcon(string key, string fullPath)
    {
        using Icon? icon = Icon.ExtractAssociatedIcon(fullPath);
        if (icon == null) return null;
        BitmapSource? img = ToFrozenBitmapSource(icon.Handle);
        if (img != null)
        {
            SaveIconToDiskCache(key, img);
        }
        return img;
    }

    private static string GetDiskCachePath(string exeKey)
    {
        string safe = string.Concat(exeKey.ToLowerInvariant().Split(Path.GetInvalidFileNameChars()));
        return Path.Combine(IconCacheDir, safe + ".png");
    }

    private static BitmapSource? LoadIconFromDiskCache(string exeKey)
    {
        try
        {
            string path = GetDiskCachePath(exeKey);
            if (!File.Exists(path)) return null;
            byte[] bytes = File.ReadAllBytes(path);
            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.DecodePixelWidth = 16;
            bmp.DecodePixelHeight = 16;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private static void SaveIconToDiskCache(string exeKey, BitmapSource bmp)
    {
        try
        {
            Directory.CreateDirectory(IconCacheDir);
            string path = GetDiskCachePath(exeKey);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
            encoder.Save(fs);
        }
        catch { }
    }

    private static string? FindRunningExePath(string exeFileName)
    {
        string procName = Path.GetFileNameWithoutExtension(exeFileName);
        foreach (var p in Process.GetProcessesByName(procName))
        {
            try
            {
                string? fn = GetProcessExecutablePath(p);
                if (!string.IsNullOrEmpty(fn)) return fn;
            }
            catch { }
            finally
            {
                p.Dispose();
            }
        }
        return null;
    }

    private static string? TryFindExeInRegistryAppPaths(string exeFileName)
    {
        try
        {
            foreach (RegistryHive hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
                using var sub = baseKey.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{exeFileName}");
                if (sub?.GetValue(null) is string val)
                {
                    string clean = val.Trim().Trim('"');
                    if (File.Exists(clean)) return clean;
                }
            }
        }
        catch { }
        return null;
    }

    private static string? TryFindExeInMuiCache(string exeFileName)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache");
            if (key == null) return null;
            foreach (string valName in key.GetValueNames())
            {
                string candidate = valName;
                if (candidate.EndsWith(".FriendlyAppName", StringComparison.OrdinalIgnoreCase))
                    candidate = candidate[..^".FriendlyAppName".Length];
                else if (candidate.EndsWith(".ApplicationCompany", StringComparison.OrdinalIgnoreCase))
                    candidate = candidate[..^".ApplicationCompany".Length];
                else
                    continue;

                if (Path.GetFileName(candidate).Equals(exeFileName, StringComparison.OrdinalIgnoreCase) && File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }
        catch { }
        return null;
    }

    private static readonly Lazy<ImageSource> DefaultIconLazy = new(() =>
    {
        var group = new DrawingGroup();
        var borderPen = new System.Windows.Media.Pen(new SolidColorBrush(System.Windows.Media.Color.FromRgb(148, 163, 184)), 1.2);
        var bgBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(239, 246, 255));
        var barBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(147, 197, 253));
        group.Children.Add(new GeometryDrawing(bgBrush, borderPen, new RectangleGeometry(new Rect(1, 2, 14, 12), 2.5, 2.5)));
        group.Children.Add(new GeometryDrawing(barBrush, null, new RectangleGeometry(new Rect(2, 3, 12, 3.2), 1, 1)));
        var img = new DrawingImage(group);
        img.Freeze();
        return img;
    });

    public static ImageSource DefaultAppIcon => DefaultIconLazy.Value;

    private static BitmapSource? ToFrozenBitmapSource(IntPtr hIcon)
    {
        if (hIcon == IntPtr.Zero) return null;
        var src = Imaging.CreateBitmapSourceFromHIcon(
            hIcon,
            Int32Rect.Empty,
            BitmapSizeOptions.FromWidthAndHeight(24, 24));
        src.Freeze();
        return src;
    }
}
