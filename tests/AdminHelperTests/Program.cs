using System.Xml.Linq;
using OpenKeyStudio.Services;

int passed = 0;
void Assert(bool cond, string msg)
{
    if (!cond) throw new Exception($"FAIL: {msg}");
    passed++;
}

// 1. BuildRelaunchArguments
Assert(AdminHelper.BuildRelaunchArguments(false, false, false) == "", "empty args");
Assert(AdminHelper.BuildRelaunchArguments(true, false, true, 1234) == "--minimized --no-elevate --wait-pid 1234", "minimized + no-elevate + wait-pid");
Assert(AdminHelper.BuildRelaunchArguments(false, true, true, 42) == "--show-window --no-elevate --wait-pid 42", "show-window + no-elevate + wait-pid");

// 2. ParseWaitPid
Assert(AdminHelper.ParseWaitPid(new[] { "--minimized" }) == null, "no wait-pid");
Assert(AdminHelper.ParseWaitPid(new[] { "--wait-pid", "9876" }) == 9876, "valid wait-pid");
Assert(AdminHelper.ParseWaitPid(new[] { "--wait-pid", "abc" }) == null, "invalid wait-pid");
Assert(AdminHelper.ParseWaitPid(new[] { "--wait-pid", "-5" }) == null, "negative wait-pid");
Assert(AdminHelper.ParseWaitPid(new[] { "--wait-pid" }) == null, "missing wait-pid value");

// 3. BuildStartupTaskXml produces valid XML with escaped paths and HighestAvailable run level
string userId = @"PC\Admin & Test";
string exePath = @"C:\Apps\OpenKey & Studio\OpenKeyStudio.exe";
string xml = AdminHelper.BuildStartupTaskXml(userId, exePath, AdminHelper.ArgMinimized);
var doc = XDocument.Parse(xml);
XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
Assert(doc.Root?.Element(ns + "Principals")?.Element(ns + "Principal")?.Element(ns + "RunLevel")?.Value == "HighestAvailable", "RunLevel HighestAvailable");
Assert(doc.Root?.Element(ns + "Principals")?.Element(ns + "Principal")?.Element(ns + "LogonType")?.Value == "InteractiveToken", "LogonType InteractiveToken");
Assert(doc.Root?.Element(ns + "Principals")?.Element(ns + "Principal")?.Element(ns + "UserId")?.Value == userId, "UserId escaped roundtrip");
Assert(doc.Root?.Element(ns + "Triggers")?.Element(ns + "LogonTrigger")?.Element(ns + "UserId")?.Value == userId, "LogonTrigger UserId roundtrip");
Assert(doc.Root?.Element(ns + "Actions")?.Element(ns + "Exec")?.Element(ns + "Command")?.Value == exePath, "Command escaped roundtrip");
Assert(doc.Root?.Element(ns + "Actions")?.Element(ns + "Exec")?.Element(ns + "Arguments")?.Value == "--minimized", "Arguments minimized");
Assert(doc.Root?.Element(ns + "Settings")?.Element(ns + "ExecutionTimeLimit")?.Value == "PT0S", "No time limit PT0S");
Assert(doc.Root?.Element(ns + "Settings")?.Element(ns + "DisallowStartIfOnBatteries")?.Value == "false", "Allow on batteries");
Assert(doc.Root?.Element(ns + "Settings")?.Element(ns + "MultipleInstancesPolicy")?.Value == "IgnoreNew", "IgnoreNew policy");

// 4. IsElevated runs cleanly without exception
bool elevated = AdminHelper.IsElevated();
Assert(elevated || !elevated, "IsElevated callable");

Console.WriteLine($"AdminHelperTests PASSED ({passed} checks, elevated={elevated})");
