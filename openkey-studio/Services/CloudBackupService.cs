using System;
using System.IO;
using System.Text.Json;
using OpenKeyStudio.Models;

namespace OpenKeyStudio.Services;

public static class CloudBackupService
{
    public const string BackupFolderName = "OpenKeyStudio-Backup";

    public sealed class SyncMetadata
    {
        public string MachineName { get; set; } = Environment.MachineName;
        public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
        public int MacroCount { get; set; }
        public int SpecialRuleCount { get; set; }
    }

    public static (string Label, string FolderPath) DetectBestAutoBackupFolder()
    {
        // 1. Google Drive Desktop / DriveSync folders across fixed drives
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                foreach (string name in new[] { "DriveSync", "My Drive", "Google Drive" })
                {
                    string p = Path.Combine(drive.RootDirectory.FullName, name);
                    if (Directory.Exists(p))
                    {
                        return ($"Google Drive ({name})", Path.Combine(p, BackupFolderName));
                    }
                }
            }
        }
        catch { }

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (string sub in new[] { "Google Drive", "My Drive" })
        {
            string p = Path.Combine(userProfile, sub);
            if (Directory.Exists(p))
            {
                return ("Google Drive", Path.Combine(p, BackupFolderName));
            }
        }

        // 2. Built-in Windows OneDrive
        foreach (string envName in new[] { "OneDriveConsumer", "OneDrive", "OneDriveCommercial" })
        {
            string? od = Environment.GetEnvironmentVariable(envName);
            if (!string.IsNullOrWhiteSpace(od) && Directory.Exists(od))
            {
                return ("OneDrive", Path.Combine(od, BackupFolderName));
            }
        }

        // 3. Dropbox
        string dropbox = Path.Combine(userProfile, "Dropbox");
        if (Directory.Exists(dropbox))
        {
            return ("Dropbox", Path.Combine(dropbox, BackupFolderName));
        }

        // 4. Local rolling fallback folder if no cloud drive desktop client is installed
        string localFallback = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OpenKeyStudio",
            BackupFolderName);
        return ("Sao lưu cục bộ", localFallback);
    }

    public static void EnsureFolderConfigured(AppConfig cfg)
    {
        if (string.IsNullOrWhiteSpace(cfg.SyncFolderPath))
        {
            cfg.SyncFolderPath = DetectBestAutoBackupFolder().FolderPath;
        }
    }

    /// <summary>
    /// On a fresh machine (no local config.json yet), automatically restore settings, macros and icons
    /// from the detected Cloud folder if a previous backup already exists there.
    /// </summary>
    public static bool TryAutoRestoreOnFreshMachine()
    {
        if (File.Exists(AppConfig.ConfigPath)) return false;

        var (_, cloudFolder) = DetectBestAutoBackupFolder();
        string remoteCfg = Path.Combine(cloudFolder, "config.json");
        string remoteMacros = Path.Combine(cloudFolder, "macros.txt");
        if (!File.Exists(remoteCfg) && !File.Exists(remoteMacros)) return false;

        var (ok, _) = RestoreFromFolder(cloudFolder, cloudFolder);
        return ok;
    }

    public static DateTime? PushToFolder(string targetFolder, AppConfig cfg, int macroCount)
    {
        if (string.IsNullOrWhiteSpace(targetFolder)) return null;
        try
        {
            Directory.CreateDirectory(targetFolder);

            if (File.Exists(AppConfig.ConfigPath))
            {
                File.Copy(AppConfig.ConfigPath, Path.Combine(targetFolder, "config.json"), overwrite: true);
            }
            if (File.Exists(AppConfig.MacroPath))
            {
                File.Copy(AppConfig.MacroPath, Path.Combine(targetFolder, "macros.txt"), overwrite: true);
            }

            string srcIcons = Path.Combine(AppConfig.AppDataDir, "icons");
            if (Directory.Exists(srcIcons))
            {
                string dstIcons = Path.Combine(targetFolder, "icons");
                Directory.CreateDirectory(dstIcons);
                foreach (string file in Directory.GetFiles(srcIcons, "*.png"))
                {
                    File.Copy(file, Path.Combine(dstIcons, Path.GetFileName(file)), overwrite: true);
                }
            }

            DateTime now = DateTime.UtcNow;
            var meta = new SyncMetadata
            {
                MachineName = Environment.MachineName,
                UpdatedUtc = now,
                MacroCount = macroCount,
                SpecialRuleCount = cfg.SpecialRules.Count
            };
            File.WriteAllText(
                Path.Combine(targetFolder, "sync-meta.json"),
                JsonSerializer.Serialize(meta, new JsonSerializerOptions { WriteIndented = true }));
            return now;
        }
        catch
        {
            return null;
        }
    }

    public static bool PullIfNewerFromOtherMachine(string? folder, DateTime localLastSyncUtc, out DateTime remoteUtc)
    {
        remoteUtc = default;
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return false;

        var meta = TryReadMeta(folder);
        if (meta == null) return false;
        if (string.Equals(meta.MachineName, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        DateTime localCfgTime = File.Exists(AppConfig.ConfigPath)
            ? File.GetLastWriteTimeUtc(AppConfig.ConfigPath)
            : DateTime.MinValue;
        DateTime baseline = localLastSyncUtc > localCfgTime ? localLastSyncUtc : localCfgTime;

        if (meta.UpdatedUtc <= baseline.AddSeconds(3)) return false;

        var (ok, _) = RestoreFromFolder(folder, folder);
        if (ok)
        {
            remoteUtc = meta.UpdatedUtc;
            return true;
        }
        return false;
    }

    public static (bool Ok, string Message) RestoreFromFolder(string sourceDir, string preserveSyncFolder)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(sourceDir) || !Directory.Exists(sourceDir))
            {
                return (false, "Không tìm thấy thư mục đồng bộ.");
            }

            string cfgFile = Path.Combine(sourceDir, "config.json");
            string macroFile = Path.Combine(sourceDir, "macros.txt");
            if (!File.Exists(cfgFile) && !File.Exists(macroFile))
            {
                return (false, "Chưa có dữ liệu sao lưu trong thư mục đồng bộ.");
            }

            Directory.CreateDirectory(AppConfig.AppDataDir);

            if (File.Exists(cfgFile))
            {
                var imported = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(cfgFile));
                if (imported != null)
                {
                    if (!string.IsNullOrEmpty(imported.LdAdbPath) && !File.Exists(imported.LdAdbPath))
                    {
                        imported.LdAdbPath = "";
                        imported.LdSerial = "";
                        imported.LdAutoDetect = true;
                    }
                    imported.CloudSyncEnabled = true;
                    imported.SyncFolderPath = preserveSyncFolder;
                    File.WriteAllText(AppConfig.ConfigPath,
                        JsonSerializer.Serialize(imported, new JsonSerializerOptions { WriteIndented = true }));
                }
            }

            if (File.Exists(macroFile))
            {
                File.Copy(macroFile, AppConfig.MacroPath, overwrite: true);
            }

            string srcIcons = Path.Combine(sourceDir, "icons");
            if (Directory.Exists(srcIcons))
            {
                string dstIcons = Path.Combine(AppConfig.AppDataDir, "icons");
                Directory.CreateDirectory(dstIcons);
                foreach (string png in Directory.GetFiles(srcIcons, "*.png"))
                {
                    File.Copy(png, Path.Combine(dstIcons, Path.GetFileName(png)), overwrite: true);
                }
            }

            return (true, "Đã đồng bộ cài đặt từ Đám mây.");
        }
        catch (Exception ex)
        {
            return (false, $"Lỗi đồng bộ: {ex.Message}");
        }
    }

    public static SyncMetadata? TryReadMeta(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return null;
        string metaPath = Path.Combine(folder, "sync-meta.json");
        if (!File.Exists(metaPath)) return null;
        try
        {
            return JsonSerializer.Deserialize<SyncMetadata>(File.ReadAllText(metaPath));
        }
        catch
        {
            return null;
        }
    }
}
