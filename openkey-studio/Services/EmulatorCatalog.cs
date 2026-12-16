using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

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

    private const uint TH32CS_SNAPPROCESS = 0x00000002;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PROCESSENTRY32W
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32FirstW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32NextW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref int lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    public static (EmulatorProfile? Profile, string? ExePath, string? AdbPath) FindRunningEmulator(string? preferredExe = null)
    {
        var preferredProfile = FindProfileByExe(preferredExe);
        var runningPids = SnapshotEmulatorProcesses();
        if (runningPids.Count == 0)
        {
            return (preferredProfile, null, null);
        }

        if (preferredProfile != null)
        {
            var found = FindPathFromSnapshot(preferredProfile, runningPids);
            if (found.ExePath != null) return (preferredProfile, found.ExePath, found.AdbPath);
        }

        foreach (var profile in Profiles)
        {
            var found = FindPathFromSnapshot(profile, runningPids);
            if (found.ExePath != null) return (profile, found.ExePath, found.AdbPath);
        }
        return (preferredProfile, null, null);
    }

    private static List<(string Exe, uint Pid)> SnapshotEmulatorProcesses()
    {
        var matches = new List<(string Exe, uint Pid)>(4);
        IntPtr snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return matches;

        try
        {
            var entry = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
            if (!Process32FirstW(snap, ref entry)) return matches;

            do
            {
                if (IsEmulatorExe(entry.szExeFile))
                {
                    matches.Add((entry.szExeFile, entry.th32ProcessID));
                }
            }
            while (Process32NextW(snap, ref entry));
        }
        finally
        {
            CloseHandle(snap);
        }
        return matches;
    }

    private static (string? ExePath, string? AdbPath) FindPathFromSnapshot(
        EmulatorProfile profile, List<(string Exe, uint Pid)> runningPids)
    {
        foreach (string exe in profile.ProcessExes)
        {
            foreach (var (procExe, pid) in runningPids)
            {
                if (!procExe.Equals(exe, StringComparison.OrdinalIgnoreCase)) continue;
                string? fullPath = TryQueryProcessPath(pid);
                if (!string.IsNullOrEmpty(fullPath))
                {
                    string? adb = FindAdbForExecutable(profile, fullPath);
                    return (fullPath, adb);
                }
            }
        }
        return (null, null);
    }

    private static string? TryQueryProcessPath(uint pid)
    {
        IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hProc == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            return QueryFullProcessImageName(hProc, 0, sb, ref size) && size > 0
                ? sb.ToString(0, size)
                : null;
        }
        finally
        {
            CloseHandle(hProc);
        }
    }
}
