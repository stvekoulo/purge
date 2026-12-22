using System.Diagnostics;
using System.Text;
using System.Xml.Linq;

namespace PurgeWin.Services;

/// Registers the reminder in the Windows Task Scheduler. The XML form is the only one
/// that lets a missed noon run start later and lets a laptop on battery be reminded:
/// "schtasks /SC" silently skips both cases.
internal static class ScheduledTask
{
    private const string Name = "PurgeSafeCleanup";

    internal static bool Create(string frequency, string exe, string name = Name)
    {
        var file = Path.Combine(Path.GetTempPath(), $"purge-task-{Guid.NewGuid():N}.xml");
        try
        {
            // schtasks refuses every encoding except UTF-16.
            File.WriteAllText(file, "<?xml version=\"1.0\" encoding=\"UTF-16\"?>" + Xml(frequency, exe, DateTime.Now), Encoding.Unicode);
            return Run(["/Create", "/TN", name, "/XML", file, "/F"]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        finally { try { File.Delete(file); } catch { } }
    }

    internal static bool Delete(string name = Name) => Run(["/Delete", "/TN", name, "/F"], allowMissing: true);

    internal static XElement Xml(string frequency, string exe, DateTime now)
    {
        XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        XElement Months(int step) => new(ns + "Months", Enumerable.Range(0, 12 / step)
            .Select(i => (now.Month - 1 + i * step) % 12).Order()
            .Select(m => new XElement(ns + System.Globalization.CultureInfo.InvariantCulture.DateTimeFormat.MonthNames[m])));
        XElement Monthly(int step) => new(ns + "ScheduleByMonth",
            new XElement(ns + "DaysOfMonth", new XElement(ns + "Day", 1)), Months(step));
        var schedule = frequency switch
        {
            // Large intervals do not fit a trigger. Wake at noon and check the
            // due date before scanning, including after a missed day.
            "custom" => new XElement(ns + "ScheduleByDay", new XElement(ns + "DaysInterval", 1)),
            "weekly" => new XElement(ns + "ScheduleByWeek", new XElement(ns + "WeeksInterval", 1),
                new XElement(ns + "DaysOfWeek", new XElement(ns + "Monday"))),
            "quarterly" => Monthly(3),
            _ => Monthly(1),
        };
        return new XElement(ns + "Task", new XAttribute("version", "1.2"),
            new XElement(ns + "Triggers", new XElement(ns + "CalendarTrigger",
                new XElement(ns + "StartBoundary", now.ToString("yyyy-MM-dd") + "T12:00:00"),
                new XElement(ns + "Enabled", true), schedule)),
            new XElement(ns + "Principals", new XElement(ns + "Principal", new XAttribute("id", "Author"),
                new XElement(ns + "LogonType", "InteractiveToken"), new XElement(ns + "RunLevel", "LeastPrivilege"))),
            new XElement(ns + "Settings",
                new XElement(ns + "MultipleInstancesPolicy", "IgnoreNew"),
                new XElement(ns + "DisallowStartIfOnBatteries", false), new XElement(ns + "StopIfGoingOnBatteries", false),
                new XElement(ns + "StartWhenAvailable", true), new XElement(ns + "ExecutionTimeLimit", "PT1H")),
            new XElement(ns + "Actions", new XAttribute("Context", "Author"), new XElement(ns + "Exec",
                new XElement(ns + "Command", exe), new XElement(ns + "Arguments", "--scheduled-clean"))));
    }

    private static bool Run(IReadOnlyList<string> arguments, bool allowMissing = false)
    {
        try
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"))
            {
                CreateNoWindow = true, UseShellExecute = false,
            };
            foreach (var arg in arguments) psi.ArgumentList.Add(arg);
            using var p = Process.Start(psi);
            if (p is null || !p.WaitForExit(10_000)) return false;
            return p.ExitCode == 0 || (allowMissing && p.ExitCode == 1);
        }
        catch { return false; }
    }
}
