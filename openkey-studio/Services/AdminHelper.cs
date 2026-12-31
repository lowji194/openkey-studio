using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;

namespace OpenKeyStudio.Services;

public static class AdminHelper
{
    public const string StartupTaskName = "OpenKeyStudio";
    public const string ArgMinimized = "--minimized";
    public const string ArgNoElevate = "--no-elevate";
    public const string ArgShowWindow = "--show-window";
    public const string ArgWaitPid = "--wait-pid";

    private static readonly Lazy<bool> ElevatedLazy = new(() =>
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    });

    public static bool IsElevated() => ElevatedLazy.Value;

    public static string GetCurrentExePath()
    {
        string? processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath)) return processPath;
        try
        {
            return Process.GetCurrentProcess().MainModule?.FileName ?? "";
        }
        catch
        {
            return "";
        }
    }

    public static int? ParseWaitPid(string[] args)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals(ArgWaitPid, StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(args[i + 1], out int pid) && pid > 0)
            {
                return pid;
            }
        }
        return null;
    }

    public static void WaitForProcessExit(int pid, int timeoutMs = 5000)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            if (!proc.HasExited)
            {
                proc.WaitForExit(Math.Clamp(timeoutMs, 100, 15000));
            }
        }
        catch
        {
            // Process already exited or inaccessible
        }
    }

    public static string BuildRelaunchArguments(bool minimized, bool showWindow, bool noElevate, int? waitPid = null)
    {
        var parts = new List<string>(4);
        if (minimized) parts.Add(ArgMinimized);
        if (showWindow) parts.Add(ArgShowWindow);
        if (noElevate) parts.Add(ArgNoElevate);
        if (waitPid.HasValue && waitPid.Value > 0)
        {
            parts.Add(ArgWaitPid);
            parts.Add(waitPid.Value.ToString());
        }
        return string.Join(" ", parts);
    }

    public static (bool Started, bool Cancelled, string ErrorMessage) TryRestartElevated(
        bool minimized,
        bool showWindowOnStart)
    {
        string exePath = GetCurrentExePath();
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            return (false, false, "Không tìm thấy tệp ứng dụng để khởi động lại.");
        }

        string args = BuildRelaunchArguments(
            minimized: minimized,
            showWindow: showWindowOnStart,
            noElevate: true,
            waitPid: Environment.ProcessId);

        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = args,
            WorkingDirectory = Path.GetDirectoryName(exePath) ?? "",
            UseShellExecute = true,
            Verb = "runas"
        };

        try
        {
            var proc = Process.Start(psi);
            return proc != null
                ? (true, false, "")
                : (false, false, "Không thể khởi động lại ứng dụng với quyền quản trị.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) // ERROR_CANCELLED
        {
            return (false, true, "Bạn đã hủy cấp quyền quản trị.");
        }
        catch
        {
            return (false, false, "Không thể khởi động lại ứng dụng với quyền quản trị.");
        }
    }

    public static string BuildStartupTaskXml(string userId, string exePath, string arguments = ArgMinimized)
    {
        string escUser = SecurityElement.Escape(userId) ?? "";
        string escExe = SecurityElement.Escape(exePath) ?? "";
        string escArgs = SecurityElement.Escape(arguments) ?? "";
        string escWorkDir = SecurityElement.Escape(Path.GetDirectoryName(exePath) ?? "") ?? "";

        return $"""
<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo>
    <Description>Khởi động OpenKey Studio cùng Windows với quyền quản trị</Description>
  </RegistrationInfo>
  <Triggers>
    <LogonTrigger>
      <Enabled>true</Enabled>
      <UserId>{escUser}</UserId>
    </LogonTrigger>
  </Triggers>
  <Principals>
    <Principal id="Author">
      <UserId>{escUser}</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>false</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>false</Hidden>
    <RunOnlyIfIdle>false</RunOnlyIfIdle>
    <WakeToRun>false</WakeToRun>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>5</Priority>
  </Settings>
  <Actions Context="Author">
    <Exec>
      <Command>{escExe}</Command>
      <Arguments>{escArgs}</Arguments>
      <WorkingDirectory>{escWorkDir}</WorkingDirectory>
    </Exec>
  </Actions>
</Task>
""";
    }

    public static bool IsStartupTaskExists()
    {
        return RunSchtasks("/Query", "/TN", StartupTaskName) == 0;
    }

    public static bool CreateOrUpdateStartupTask(string exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath)) return false;

        string userId;
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            userId = identity.Name;
        }
        catch
        {
            return false;
        }
        if (string.IsNullOrWhiteSpace(userId)) return false;

        string xmlPath = Path.Combine(Path.GetTempPath(), $"openkey-task-{Guid.NewGuid():N}.xml");
        try
        {
            string xml = BuildStartupTaskXml(userId, exePath, ArgMinimized);
            File.WriteAllText(xmlPath, xml, Encoding.Unicode);
            return RunSchtasks("/Create", "/F", "/TN", StartupTaskName, "/XML", xmlPath) == 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            try
            {
                if (File.Exists(xmlPath)) File.Delete(xmlPath);
            }
            catch { }
        }
    }

    public static bool DeleteStartupTask()
    {
        if (!IsStartupTaskExists()) return true;
        return RunSchtasks("/Delete", "/F", "/TN", StartupTaskName) == 0;
    }

    private static int RunSchtasks(params string[] args)
    {
        try
        {
            string schtasksPath = Path.Combine(Environment.SystemDirectory, "schtasks.exe");
            var psi = new ProcessStartInfo
            {
                FileName = schtasksPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (string a in args) psi.ArgumentList.Add(a);

            using var proc = Process.Start(psi);
            if (proc == null) return -1;
            if (!proc.WaitForExit(8000))
            {
                try { proc.Kill(); } catch { }
                return -1;
            }
            return proc.ExitCode;
        }
        catch
        {
            return -1;
        }
    }
}
