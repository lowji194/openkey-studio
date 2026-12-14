using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace OpenKeyStudio.Services;

public sealed record EmulatorProfile(
    string Id,
    string DisplayName,
    string[] ProcessExes,
    string[] AdbExeNames,
    string[] DefaultConnectHosts);

public static class EmulatorCatalog
{
    public static readonly EmulatorProfile[] Profiles =
    {
        new("ldplayer", "LDPlayer",
            new[] { "dnplayer.exe" },
            new[] { "adb.exe" },
            Array.Empty<string>()),

        new("nox", "NoxPlayer",
            new[] { "Nox.exe", "NoxVMHandle.exe" },
            new[] { "nox_adb.exe", "adb.exe" },
            new[] { "127.0.0.1:62001", "127.0.0.1:62025" }),

        new("mumu", "MuMuPlayer",
            new[] { "MuMuPlayer.exe", "MuMuNxDevice.exe", "NemuPlayer.exe" },
            new[] { "adb.exe" },
            new[] { "127.0.0.1:16384", "127.0.0.1:7555" }),

        new("bluestacks", "BlueStacks",
            new[] { "HD-Player.exe" },
            new[] { "HD-Adb.exe", "adb.exe" },
            new[] { "127.0.0.1:5555" }),

        new("memu", "MEmu",
            new[] { "MEmu.exe" },
            new[] { "adb.exe" },
            new[] { "127.0.0.1:21503" }),
    };

    public static EmulatorProfile? FindProfileByExe(string? exeName)
    {
        if (string.IsNullOrWhiteSpace(exeName)) return null;
        string file = Path.GetFileName(exeName);
        foreach (var p in Profiles)
        {
            if (p.ProcessExes.Any(x => x.Equals(file, StringComparison.OrdinalIgnoreCase)))
            {
                return p;
            }
        }
        return null;
    }

    public static bool IsEmulatorExe(string? exeName) => FindProfileByExe(exeName) != null;

    public static string GetFriendlyName(string? exeName)
    {
        if (string.IsNullOrWhiteSpace(exeName)) return "Windows";
        var profile = FindProfileByExe(exeName);
        if (profile != null) return profile.DisplayName;
        return Path.GetFileNameWithoutExtension(exeName);
    }

    public static string? FindAdbForExecutable(EmulatorProfile profile, string? exeFullPath)
    {
        if (string.IsNullOrEmpty(exeFullPath)) return null;
        string? dir = Path.GetDirectoryName(exeFullPath);
        if (string.IsNullOrEmpty(dir)) return null;

        string? parent = Directory.GetParent(dir)?.FullName;
        var searchDirs = new List<string>
        {
            dir,
            Path.Combine(dir, "bin"),
            Path.Combine(dir, "shell"),
            Path.Combine(dir, "nx_main"),
            Path.Combine(dir, "vinput"),
        };
        if (!string.IsNullOrEmpty(parent))
        {
            searchDirs.Add(parent);
            searchDirs.Add(Path.Combine(parent, "bin"));
            searchDirs.Add(Path.Combine(parent, "shell"));
            searchDirs.Add(Path.Combine(parent, "nx_main"));
            searchDirs.Add(Path.Combine(parent, "vinput"));
        }

        foreach (string d in searchDirs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(d)) continue;
            foreach (string adbName in profile.AdbExeNames)
            {
                string candidate = Path.Combine(d, adbName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }
        return null;
    }

    public static (EmulatorProfile? Profile, string? ExePath, string? AdbPath) FindRunningEmulator(string? preferredExe = null)
    {
        var preferredProfile = FindProfileByExe(preferredExe);
        if (preferredProfile != null)
        {
            var found = FindRunningForProfile(preferredProfile);
            if (found.ExePath != null) return (preferredProfile, found.ExePath, found.AdbPath);
        }

        foreach (var profile in Profiles)
        {
            var found = FindRunningForProfile(profile);
            if (found.ExePath != null) return (profile, found.ExePath, found.AdbPath);
        }
        return (preferredProfile, null, null);
    }

    private static (string? ExePath, string? AdbPath) FindRunningForProfile(EmulatorProfile profile)
    {
        foreach (string exe in profile.ProcessExes)
        {
            string procName = Path.GetFileNameWithoutExtension(exe);
            foreach (var proc in Process.GetProcessesByName(procName))
            {
                try
                {
                    string? fullPath = AppIconHelper.GetProcessExecutablePath(proc);
                    if (!string.IsNullOrEmpty(fullPath))
                    {
                        string? adb = FindAdbForExecutable(profile, fullPath);
                        return (fullPath, adb);
                    }
                }
                catch { }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        return (null, null);
    }
}
