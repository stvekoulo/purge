using System.Diagnostics;
using Microsoft.Win32;
using PurgeWin.Models;
using PurgeWin.Utilities;

namespace PurgeWin.Services;

/// Purge for Windows:
/// 1) Windows Startup registration (HKCU\...\Run\Purge)
/// 2) Windows Scheduled Task registration (schtasks.exe /Create /TN "PurgeSafeCleanup")
/// 3) Headless "--scheduled-clean" runner
/// 4) Self-uninstaller (removes startup, scheduled task, and optionally %LOCALAPPDATA%\Purge)
public static class SystemIntegration
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "Purge";
    private const string ScheduledTaskName = "PurgeSafeCleanup";

    public static bool IsLaunchAtStartupEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return !string.IsNullOrEmpty(key?.GetValue(RunValueName) as string);
        }
        catch { return false; }
    }

    /// Registrations from before --tray existed opened a full window at every sign-in.
    /// Only this copy's own entry is upgraded: a portable or test build must not take over the installed one.
    public static void UpgradeLaunchAtStartup()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        if (key?.GetValue(RunValueName) is string value && Environment.ProcessPath is { } exe
            && value.Trim().Trim('"').Equals(exe, StringComparison.OrdinalIgnoreCase))
            SetLaunchAtStartup(true);
    }

    public static bool SetLaunchAtStartup(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key is null) return false;
            if (enabled)
            {
                var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Purge.exe");
                key.SetValue(RunValueName, $"\"{exe}\" --tray"); // starts in the tray, without a window
            }
            else
            {
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
            }
            return true;
        }
        catch { return false; }
    }

    public static bool ApplyScheduledCleaning(string frequency, int amount = 0, string unit = "")
    {
        try
        {
            if (frequency == "off")
            {
                return RunSchtasks(["/Delete", "/TN", ScheduledTaskName, "/F"], allowMissing: true);
            }

            if (frequency is not ("weekly" or "monthly" or "quarterly" or "custom")
                || (frequency == "custom" && ScheduledCleanup.IntervalDays(amount, unit) == 0)) return false;
            var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Purge.exe");
            string[] scheduleArgs = frequency switch
            {
                // Large intervals do not fit /MO. Wake at noon and check the
                // due date before scanning, including after a missed day.
                "custom" => ["/SC", "DAILY", "/ST", "12:00"],
                "weekly" => ["/SC", "WEEKLY", "/D", "MON", "/ST", "12:00"],
                "quarterly" => ["/SC", "MONTHLY", "/MO", "3", "/D", "1", "/ST", "12:00"],
                _ => ["/SC", "MONTHLY", "/D", "1", "/ST", "12:00"],
            };
            string[] args = ["/Create", "/TN", ScheduledTaskName, "/TR", $"\"{exe}\" --scheduled-clean", ..scheduleArgs, "/F"];
            return RunSchtasks(args);
        }
        catch { return false; }
    }

    // A scheduled process only records a due date and posts a local reminder.
    // The interactive window owns all review, scan and cleanup operations.
    public static async Task RunScheduledReminderAsync()
    {
        var settings = AppData.Load<AppSettings>("settings.json");
        if (settings.ScheduledFrequency is not ("weekly" or "monthly" or "quarterly" or "custom")) return;
        var approval = AppData.Load<ScheduleApproval>("schedule-approval.json");
        var now = DateTime.Now;
        if (settings.ScheduledFrequency == "custom" &&
            (ScheduledCleanup.CustomDueDate(settings, approval) is not { } due || due > DateOnly.FromDateTime(now))) return;
        var pending = new ScheduleReminder { PlanId = settings.ScheduledPlanId, Created = now };
        AppData.Save(ScheduleReminder.FileName, pending);
        if (!Environment.UserInteractive || !pending.IsDue(settings, approval, now)) return;
        Loc.SetLanguage(settings.Language);
        await TrayIconService.ShowScheduledReminderAsync();
    }

    public static void UninstallPurge(bool removeAppData)
    {
        try
        {
            SetLaunchAtStartup(false);
            RunSchtasks(["/Delete", "/TN", ScheduledTaskName, "/F"], allowMissing: true);
            if (removeAppData && Directory.Exists(AppData.Folder))
            {
                RecycleBin.MoveToRecycleBin(AppData.Folder);
            }
        }
        catch (Exception ex) { App.LogCrash("Uninstall cleanup", ex); }
    }

    private static bool RunSchtasks(IReadOnlyList<string> arguments, bool allowMissing = false)
    {
        try
        {
            var schtasksExe = Path.Combine(Environment.SystemDirectory, "schtasks.exe");
            var psi = new ProcessStartInfo(schtasksExe)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
            };
            foreach (var arg in arguments) psi.ArgumentList.Add(arg);
            using var p = Process.Start(psi);
            if (p is null || !p.WaitForExit(4000)) return false;
            return p.ExitCode == 0 || (allowMissing && p.ExitCode == 1);
        }
        catch { return false; }
    }
}
