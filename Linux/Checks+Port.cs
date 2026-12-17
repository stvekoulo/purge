namespace Purge.Linux;

/// Running apps, Git worktree locks, trash restore, leftovers and systemd units.
static class PortChecks
{
    public static void Run(string root, Action<bool, string> check)
    {
        string At(string name, string content = "x")
        {
            var path = Path.Combine(root, "port", name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
            return path;
        }
        var home = Path.Combine(root, "port", "home");

        At("proc/42/comm", "chrome\n"); At("proc/self-ish/comm", "discord\n");
        var busy = RunningApps.Busy(["chrome", "discord", "thumbnails"], Path.Combine(root, "port", "proc"));
        check(busy.SetEquals(["chrome"]), "running apps read /proc/<pid>/comm");
        check(RunningApps.CacheId(new Item(Page.Cache, "Google Chrome", "/x", 1, default)) == "chrome", "cache row maps to catalog id");

        At("home/repo/.git/HEAD"); At("home/linked/.git", "gitdir: " + Path.Combine(home, "repo", ".git", "worktrees", "linked"));
        At("home/repo/.git/worktrees/linked/HEAD");
        check(!DevAndAi.HasActiveLock(Path.Combine(home, "linked")), "idle linked worktree is cleanable");
        At("home/repo/.git/worktrees/linked/rebase-merge/x");
        check(DevAndAi.HasActiveLock(Path.Combine(home, "linked")), "worktree rebase locks its project");
        At("home/odd/.git", "not a pointer");
        check(DevAndAi.HasActiveLock(Path.Combine(home, "odd")), "unreadable .git file locks its project");

        var data = Path.Combine(home, ".local", "share");
        var original = Path.Combine(home, "Docs", "a b.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(original)!);
        At("home/.local/share/Trash/files/a b.txt", "back");
        At("home/.local/share/Trash/info/a b.txt.trashinfo",
            "[Trash Info]\nPath=" + Uri.EscapeDataString(original).Replace("%2F", "/").Replace("%5C", "\\").Replace("%3A", ":") + "\nDeletionDate=2026-01-02T03:04:05\n");
        var entries = TrashRestore.List(data);
        check(entries.Count == 1 && entries[0].Original == original, "trashinfo parsed");
        check(TrashRestore.Restore(home, entries[0]) && File.ReadAllText(original) == "back" && TrashRestore.List(data).Count == 0, "trash restore");
        check(!TrashRestore.Restore(home, entries[0]), "restore never overwrites");

        At("home/var/lib/flatpak/app/org.kept/x"); At("home/.var/app/org.kept/data/x"); At("home/.var/app/org.gone/data/x", "old data");
        var left = Leftovers.Scan(home, data, [], true, home, default).ToList();
        check(left.Count == 1 && left[0].Path.EndsWith("org.gone") && left[0].IsDir && !left[0].Safe, "flatpak leftovers");

        check(Schedule.Timer(7).Contains("OnCalendar=weekly") && Schedule.Service("/opt/p%x/purge").Contains("\"/opt/p%%x/purge\" --scheduled-clean"),
            "systemd units");
    }
}
