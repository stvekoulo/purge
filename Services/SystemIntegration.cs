using Microsoft.Win32;
using PurgeWin.Utilities;

namespace PurgeWin.Services;

/// Purge for Windows:
/// 1) Windows Startup registration (HKCU\...\Run\Purge)
/// 2) Windows Scheduled Task registration (ScheduledTask, "PurgeSafeCleanup")
/// 3) Headless "--scheduled-clean" runner
/// 4) Self-uninstaller (removes startup, scheduled task, and optionally %LOCALAPPDATA%\Purge)
public static class SystemIntegration
{
    private const string RunKeyPath = StartupManagerService.RunSubKey;
    private const string RunValueName = "Purge";

    public static bool IsLaunchAtStartupEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            if (string.IsNullOrEmpty(key?.GetValue(RunValueName) as string)) return false;
            // Task Manager disables an entry without deleting it.
            using var approved = Registry.CurrentUser.OpenSubKey(StartupManagerService.ApprovedRunSubKey, writable: false);
            return StartupManagerService.IsStartupApproved(approved, RunValueName);
        }
        catch { return false; }
    }

    /// Registrations from before --tray existed opened a full window at every sign-in.
    /// Only this copy's own entry is upgraded: a portable or test build must not take over the installed one.
    public static void UpgradeLaunchAtStartup()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key?.GetValue(RunValueName) is string value && Environment.ProcessPath is { } exe
                && value.Trim().Trim('"').Equals(exe, StringComparison.OrdinalIgnoreCase))
                key.SetValue(RunValueName, StartupCommand(exe)); // the Task Manager choice is left alone
        }
        catch { }
    }

    private static string StartupCommand(string exe) => $"\"{exe}\" --tray"; // starts in the tray, without a window

    public static bool SetLaunchAtStartup(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key is null) return false;
            if (enabled)
            {
                var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Purge.exe");
                key.SetValue(RunValueName, StartupCommand(exe));
                // An entry switched off in Task Manager would otherwise stay off.
                using var approved = Registry.CurrentUser.OpenSubKey(StartupManagerService.ApprovedRunSubKey, writable: true);
                approved?.DeleteValue(RunValueName, throwOnMissingValue: false);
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
            if (frequency == "off") return ScheduledTask.Delete();
            if (frequency is not ("weekly" or "monthly" or "quarterly" or "custom")
                || (frequency == "custom" && ScheduledCleanup.IntervalDays(amount, unit) == 0)) return false;
            return ScheduledTask.Create(frequency, Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Purge.exe"));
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
            ScheduledTask.Delete();
            if (removeAppData && Directory.Exists(AppData.Folder))
            {
                RecycleBin.MoveToRecycleBin(AppData.Folder);
            }
        }
        catch (Exception ex) { App.LogCrash("Uninstall cleanup", ex); }
    }
}
