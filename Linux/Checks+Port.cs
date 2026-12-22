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
        check(Schedule.Service("/opt/a$b/purge").Contains("\"/opt/a$$b/purge\""), "systemd path escaping");
        Settings((name, content) => At(name, content), check);
        Results(root, check);
    }

    static void Settings(Func<string, string, string> at, Action<bool, string> check)
    {
        var file = at("settings/settings.json", """{"Days":12,"Limit":500,"French":false,"History":["kept"],"Totals":null,"ExcludedPaths":["relative"]}""");
        var read = Preferences.Read(file);
        check(read is { Days: 7, Limit: 500, French: false, Totals.Count: 0, ExcludedPaths.Count: 0 } && read.History.Single() == "kept",
            "one invalid setting keeps the others");
        var window = Preferences.Read(file); var timer = Preferences.Read(file);
        timer.Record(3, 30, "timer"); timer.Save();
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(5));
        window.Record(2, 20, "window"); window.Save();
        var merged = Preferences.Read(file);
        check(merged.Totals.Sum(x => x.Files) == 5 && merged.History.Count == 3 && merged.History[0].EndsWith("window")
            && Directory.GetFiles(Path.GetDirectoryName(file)!).Length == 1, "scheduled run and open window keep both histories");
        File.WriteAllText(file, "{ broken");
        check(Preferences.Read(file).Days == 7 && File.ReadAllText(file + ".bad") == "{ broken", "corrupt settings are set aside");
    }

    static void Results(string root, Action<bool, string> check)
    {
        string At(string name) => Path.Combine(root, "home", name);
        var keeper = new Item(Page.Large, "a", At("a"), 10, default);
        var copy = new Item(Page.Duplicates, "b", At(Path.Combine("sub", "b")), 10, default, Keeper: keeper.Path, Eligible: true, GroupId: "dup-1");
        var cache = new Item(Page.Cache, "Cache npm", At("c"), 5, default, Detail: DevAndAi.Locked.Fr, Eligible: true);
        var before = new Inventory([keeper, copy, cache], 100, 50, 0, 1, 1) { Folders = new() { [Path.Combine(root, "home")] = 20, [At("sub")] = 10 } };
        var after = before.Without(new HashSet<Item> { copy });
        check(after.Rows.Count == 2 && after.Rows.Single(x => x.Path == keeper.Path).Eligible && after.TrashBytes == 11 && after.TrashCount == 2
            && after.Folders[At("sub")] == 0 && after.Folders[Path.Combine(root, "home")] == 10 && before.Rows.Count == 3, "results follow a move without a new scan");
        Texts.Translate(after.Rows, false);
        check(after.Rows.Any(x => x.Title == "npm Cache" && x.Detail == DevAndAi.Locked.En), "results change language");
        Texts.Translate(after.Rows, true);
        check(after.Rows.Any(x => x.Title == "Cache npm" && x.Detail == DevAndAi.Locked.Fr), "results change language back");
        Texts.UseCulture(true); string french = $"{1.5:0.#}"; Texts.UseCulture(false);
        check(french == "1,5" && Texts.Size(1_500_000, false) == "1.5 MB" && Texts.S(0, true) == "" && Texts.S(0, false) == "s", "numbers and plurals follow the language");
        check(LinuxCatalog.ClassifyFile("/x/Tool.AppImage") == LargeKind.DiskImage, "AppImage recognized");
    }
}
