using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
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

    public static (string Label, string FolderPath)? DetectDefaultCloudFolder()
    {
        // 1. Check Google Drive Desktop / DriveSync folders across local fixed drives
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
                        return ($"Google Drive ({p})", Path.Combine(p, BackupFolderName));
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

        // 2. Check OneDrive (built-in on most Windows 10/11 PCs)
        foreach (string envName in new[] { "OneDriveConsumer", "OneDrive", "OneDriveCommercial" })
        {
            string? od = Environment.GetEnvironmentVariable(envName);
            if (!string.IsNullOrWhiteSpace(od) && Directory.Exists(od))
            {
                return ("OneDrive", Path.Combine(od, BackupFolderName));
            }
        }

        // 3. Check Dropbox
        string dropbox = Path.Combine(userProfile, "Dropbox");
        if (Directory.Exists(dropbox))
        {
            return ("Dropbox", Path.Combine(dropbox, BackupFolderName));
        }

        return null;
    }

    public static void SyncToFolder(string targetFolder, AppConfig cfg, int macroCount)
    {
        if (string.IsNullOrWhiteSpace(targetFolder)) return;
        try
        {
            Directory.CreateDirectory(targetFolder);

            // Save portable copy of config.json (strip machine-specific ADB path only on export? keep clean copy)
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

            var meta = new SyncMetadata
            {
                MachineName = Environment.MachineName,
                UpdatedUtc = DateTime.UtcNow,
                MacroCount = macroCount,
                SpecialRuleCount = cfg.SpecialRules.Count
            };
            File.WriteAllText(
                Path.Combine(targetFolder, "sync-meta.json"),
                JsonSerializer.Serialize(meta, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    public static void ExportArchive(string archiveFilePath, AppConfig cfg, int macroCount)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "okstudio_exp_" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            Directory.CreateDirectory(tempDir);
            SyncToFolder(tempDir, cfg, macroCount);
            if (File.Exists(archiveFilePath)) File.Delete(archiveFilePath);
            ZipFile.CreateFromDirectory(tempDir, archiveFilePath, CompressionLevel.Optimal, includeBaseDirectory: false);
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
        }
    }

    public static (bool Ok, string Message) RestoreFromArchiveOrFolder(string path, AppConfig currentConfig)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "okstudio_imp_" + Guid.NewGuid().ToString("N")[..8]);
        string sourceDir = path;
        bool cleanupTemp = false;

        try
        {
            if (File.Exists(path) && (path.EndsWith(".okbackup", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
            {
                ZipFile.ExtractToDirectory(path, tempDir, overwriteFiles: true);
                sourceDir = tempDir;
                cleanupTemp = true;
            }
            else if (File.Exists(path))
            {
                sourceDir = Path.GetDirectoryName(path) ?? "";
            }

            if (string.IsNullOrEmpty(sourceDir) || !Directory.Exists(sourceDir))
            {
                return (false, "Không tìm thấy nguồn sao lưu hợp lệ.");
            }

            string cfgFile = Path.Combine(sourceDir, "config.json");
            string macroFile = Path.Combine(sourceDir, "macros.txt");
            if (!File.Exists(cfgFile) && !File.Exists(macroFile))
            {
                return (false, "Tệp/thư mục này không chứa dữ liệu sao lưu của OpenKey Studio.");
            }

            Directory.CreateDirectory(AppConfig.AppDataDir);

            // Preserve this PC's local sync folder & valid ADB path if backup came from another PC
            bool prevSyncEnabled = currentConfig.CloudSyncEnabled;
            string prevSyncFolder = currentConfig.SyncFolderPath;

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
                    if (!string.IsNullOrWhiteSpace(prevSyncFolder))
                    {
                        imported.CloudSyncEnabled = prevSyncEnabled;
                        imported.SyncFolderPath = prevSyncFolder;
                    }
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

            return (true, "Đã khôi phục cài đặt, gõ tắt và quy tắc ứng dụng thành công.");
        }
        catch (Exception ex)
        {
            return (false, $"Khôi phục thất bại: {ex.Message}");
        }
        finally
        {
            if (cleanupTemp)
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }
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
