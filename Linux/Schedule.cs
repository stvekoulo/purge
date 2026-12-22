using System.Diagnostics;
using PurgeWin.Services;

namespace Purge.Linux;

/// Unattended cleaning through a systemd user timer. Only catalog caches marked
/// safe and older than the cache-age setting go to Trash; open apps are skipped.
static class Schedule
{
    const string Unit = "purge-clean";

    public static string Service(string exe) =>
        $"[Unit]\nDescription=Purge scheduled cache cleaning\n\n[Service]\nType=oneshot\nExecStart=\"{exe.Replace("\\", "\\\\").Replace("%", "%%").Replace("$", "$$")}\" --scheduled-clean\nNice=10\nIOSchedulingClass=idle\n";

    public static string Timer(int days) =>
        $"[Unit]\nDescription=Purge scheduled cache cleaning\n\n[Timer]\nOnCalendar={(days == 7 ? "weekly" : "monthly")}\nPersistent=true\nRandomizedDelaySec=1h\n\n[Install]\nWantedBy=timers.target\n";

    // An AppImage runs from a temporary mount: point the unit at the image itself.
    static string? Executable() => LinuxUpdater.AppImage ?? Environment.ProcessPath;

    /// A new AppImage has a new file name: the timer must follow it, or it stops silently.
    public static void Refresh(string config, int days)
    {
        if (days == 0 || Executable() is not { } exe) return;
        try
        {
            var service = Path.Combine(config, "systemd", "user", Unit + ".service");
            if (File.Exists(service) && File.ReadAllText(service) == Service(exe)) return;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        Apply(config, days);
    }

    public static bool Apply(string config, int days)
    {
        if (!OperatingSystem.IsLinux() || Program.Capture != null) return false;
        var dir = Path.Combine(config, "systemd", "user");
        var service = Path.Combine(dir, Unit + ".service");
        var timer = Path.Combine(dir, Unit + ".timer");
        try
        {
            if (days == 0)
            {
                Systemctl("disable", "--now", Unit + ".timer");
                File.Delete(service); File.Delete(timer);
                return Systemctl("daemon-reload");
            }
            if (Executable() is not { } exe || exe.Contains('"') || exe.Contains('\n')) return false;
            Directory.CreateDirectory(dir);
            if (PathExpander.HasReparsePointAncestor(service) || new FileInfo(service).LinkTarget != null
                || new FileInfo(timer).LinkTarget != null) return false;
            File.WriteAllText(service, Service(exe));
            File.WriteAllText(timer, Timer(days));
            return Systemctl("daemon-reload") && Systemctl("enable", "--now", Unit + ".timer");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    static bool Systemctl(params string[] args)
    {
        if (DesktopMeta.ResolveTool("systemctl") is not { } tool) return false;
        var info = new ProcessStartInfo(tool) { UseShellExecute = false, RedirectStandardError = true };
        info.ArgumentList.Add("--user");
        foreach (var arg in args) info.ArgumentList.Add(arg);
        try
        {
            using var p = Process.Start(info);
            return p != null && p.WaitForExit(15000) && p.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    public static int Run()
    {
        if (!OperatingSystem.IsLinux() || UnixFile.geteuid() == 0) return 1;
        var settings = Preferences.Load();
        var home = DesktopPaths.Home();
        var items = new Scanner(home, long.MaxValue, settings.Days, excluded: settings.ExcludedPaths, french: settings.French)
            .Caches(default).Where(x => x.Eligible && x.Safe && !x.IsDir).ToList();
        var open = RunningApps.Busy(items.Select(RunningApps.CacheId).OfType<string>());
        items.RemoveAll(x => RunningApps.CacheId(x) is { } id && open.Contains(id));
        var moved = Trash.MoveAll(home, items, settings.ExcludedPaths).GetAwaiter().GetResult();
        long bytes = moved.Sum(x => x.Size);
        if (moved.Count > 0)
        {
            bool fr = settings.French;
            Texts.UseCulture(fr);
            string s = Texts.S(moved.Count, fr), size = Texts.Size(bytes, fr);
            settings.Record(moved.Count, bytes, fr ? $"{moved.Count} fichier{s} · {size} · nettoyage planifié" : $"{moved.Count} file{s} · {size} · scheduled cleanup");
            settings.Save();
        }
        Console.WriteLine($"{moved.Count} files, {bytes} bytes");
        return 0;
    }
}
