using PurgeWin.Models;

namespace PurgeWin.Services;

public static partial class DevScanner
{
    internal static bool CanCleanNow(DevItem item, string path, IReadOnlyList<string>? moved = null)
    {
        if (!item.CanSelect || !item.Paths.Contains(path, StringComparer.OrdinalIgnoreCase)) return false;
        switch (item.Section)
        {
            case DevSectionKind.GlobalCache:
                return true;
            case DevSectionKind.OrphanWorktree:
                return GitWorktreeInspector.Inspect(path) == GitWorktreeState.Clean;
            case DevSectionKind.AndroidAvd:
                var emulator = item.Paths.FirstOrDefault(p => p.EndsWith(".avd", StringComparison.OrdinalIgnoreCase));
                if (emulator == null) return false;
                if (!path.Equals(emulator, StringComparison.OrdinalIgnoreCase))
                    return moved?.Contains(emulator, StringComparer.OrdinalIgnoreCase) == true && !Path.Exists(emulator);
                if (!Directory.Exists(emulator)) return false;
                return !Path.Exists(Path.Combine(emulator, "hardware-qemu.ini.lock"));
            case DevSectionKind.ProjectArtifact:
                if (item.ProjectRoot is not { } root || !ScanFiles.CanWalkRoot(root)
                    || Path.Exists(Path.Combine(root, ".git", "index.lock"))
                    || Path.Exists(Path.Combine(root, ".next", "dev", "lock"))) return false;
                return ProjectRules.Any(rule => Path.Combine(root, rule.Folder).Equals(path, StringComparison.OrdinalIgnoreCase)
                    && rule.RootMarkers.Any(marker => File.Exists(Path.Combine(root, marker))
                        && !PathExpander.IsReparsePoint(Path.Combine(root, marker))));
            default:
                return false;
        }
    }

    private const long RecentOutputBytes = 100_000_000;
    private static readonly HashSet<string> SkipProjectDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", "target", "bin", "obj", "venv", "vendor", "__pycache__", "Pods",
        "AppData", "Windows", "Program Files", "Program Files (x86)", "ProgramData", "Recovery"
    };

    private static void ScanProjects(Action<DevItem> emit, int staleDays, IReadOnlyList<string> extraRoots,
        PathScope scope, HashSet<string> worktreeRoots, CancellationToken token)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            Path.Combine(home, "source"), Path.Combine(home, "repos"), Path.Combine(home, "projects"),
            Path.Combine(home, "Documents", "GitHub"), Path.Combine(home, "Developer"), Path.Combine(home, "Code")
        };
        string[] devRootNames = ["DEVS", "dev", "Projects", "Repos", "Source", "GitHub", "Workspace", "Code"];
        foreach (var drive in scope.Roots)
            foreach (var name in devRootNames) roots.Add(Path.Combine(drive, name));

        var custom = extraRoots.Select(PathScope.Normalize).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        roots.UnionWith(custom);
        var cutoff = DateTime.Now.AddDays(-(staleDays > 0 ? Math.Min(staleDays, 36500) : 180));
        var visited = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
        {
            token.ThrowIfCancellationRequested();
            if (!scope.Allows(root) || !ScanFiles.CanWalkRoot(root) || DeletionSafetyPolicy.IsSystemPath(root)) continue;
            int depth = root.Equals(home, StringComparison.OrdinalIgnoreCase) ? 1 : custom.Contains(root) ? 12 : 4;
            Walk(new DirectoryInfo(root), depth);
        }

        void Walk(DirectoryInfo folder, int remaining)
        {
            token.ThrowIfCancellationRequested();
            string path = folder.FullName;
            bool known = visited.TryGetValue(path, out int previous);
            if (known && previous >= remaining) return;
            visited[path] = remaining;
            if (!known && !PathScope.IsWithin(AppContext.BaseDirectory, path))
            {
                var claudeRoot = Path.Combine(path, ".claude", "worktrees");
                if (scope.Allows(claudeRoot) && Directory.Exists(claudeRoot)) worktreeRoots.Add(claudeRoot);
                var markers = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                bool HasMarker(string name)
                {
                    if (markers.TryGetValue(name, out var exists)) return exists;
                    var marker = Path.Combine(path, name);
                    return markers[name] = scope.Allows(marker) && File.Exists(marker) && !PathExpander.IsReparsePoint(marker);
                }
                var rules = ProjectRules.Where(r => r.RootMarkers.Any(HasMarker)
                    && scope.CanDelete(Path.Combine(path, r.Folder))
                    && ScanFiles.CanWalkRoot(Path.Combine(path, r.Folder))).ToList();
                if (rules.Count > 0 && !path.Equals(home, StringComparison.OrdinalIgnoreCase))
                {
                    bool added = !PathScope.IsWithin(path, home) && custom.Any(r => PathScope.IsWithin(path, r));
                    ScanArtifacts(folder, rules, cutoff, staleDays <= 0, added, scope, token, emit);
                }
            }
            if (remaining == 0) return;
            foreach (var child in ScanFiles.Entries(folder, token, FileAttributes.System).OfType<DirectoryInfo>())
            {
                if (child.Name.StartsWith('.') || child.Name.StartsWith('$') || SkipProjectDirs.Contains(child.Name)
                    || !scope.Allows(child.FullName)) continue;
                Walk(child, remaining - 1);
            }
        }
    }

    private static void ScanArtifacts(DirectoryInfo project, List<ArtifactRule> rules, DateTime cutoff,
        bool showAll, bool added, PathScope scope, CancellationToken token, Action<DevItem> emit)
    {
        string root = project.FullName;
        if (File.Exists(Path.Combine(root, ".git", "index.lock"))
            || File.Exists(Path.Combine(root, ".next", "dev", "lock"))) return;
        var activity = InspectActivity(project, cutoff, scope, token);
        bool recentOnly = activity == DevReview.Recent && !showAll;
        bool includesModules = !recentOnly && rules.Any(r => r.Folder == "node_modules");
        foreach (var rule in rules)
        {
            bool buildOutput = rule.Folder is "target" or ".turbo" or ".next" or @"node_modules\.cache\turbo";
            if (recentOnly && !buildOutput) continue;
            if (includesModules && rule.Folder == @"node_modules\.cache\turbo") continue;
            var path = Path.Combine(root, rule.Folder);
            if (DeletionSafetyPolicy.IsProtected(path)) continue;
            var (bytes, modified) = FolderSizing.Measure(path, token);
            if (bytes < (recentOnly ? RecentOutputBytes : 512 * 1024)) continue;
            var reason = recentOnly ? DevReview.LargeBuild : added ? DevReview.Custom : activity;
            if (modified > cutoff && activity == DevReview.None)
            {
                if (!showAll && (bytes < RecentOutputBytes || !buildOutput)) continue;
                reason = showAll ? DevReview.Recent : DevReview.LargeBuild;
            }
            emit(new DevItem
            {
                Id = $"proj:{path}", Title = $"{project.Name} — {rule.Folder}",
                Subtitle = $"{rule.ProjectType} · {root}",
                Explanation = $"Pour reconstruire ce dossier, lancez {rule.Reinstall}.",
                ExplanationEn = $"To rebuild this folder, run {rule.Reinstall}.",
                Paths = [path], Bytes = bytes, LastModified = modified,
                Level = reason == DevReview.None ? rule.Level : SafetyLevel.Medium, Review = reason,
                Section = DevSectionKind.ProjectArtifact, Icon = rule.Icon,
                ProjectRoot = root, ReinstallHint = rule.Reinstall
            });
        }
    }

    private static DevReview InspectActivity(DirectoryInfo project, DateTime cutoff, PathScope scope, CancellationToken token)
    {
        try
        {
            if (project.LastWriteTime > cutoff) return DevReview.Recent;
            var git = Path.Combine(project.FullName, ".git");
            if (scope.Allows(git) && ScanFiles.CanWalkRoot(git))
            {
                foreach (var name in new[] { "HEAD", "index", "FETCH_HEAD", "COMMIT_EDITMSG" })
                {
                    var path = Path.Combine(git, name);
                    if (scope.Allows(path) && File.Exists(path) && !PathExpander.IsReparsePoint(path)
                        && File.GetLastWriteTime(path) > cutoff) return DevReview.Recent;
                }
            }
            int remaining = 20_000;
            var pending = new Stack<DirectoryInfo>();
            pending.Push(project);
            while (pending.TryPop(out var dir))
            {
                foreach (var entry in ScanFiles.Entries(dir, token, skip: 0))
                {
                    if (--remaining < 0) return DevReview.Incomplete;
                    if (!scope.Allows(entry.FullName)) continue;
                    if (entry.LastWriteTime > cutoff) return DevReview.Recent;
                    if (entry is DirectoryInfo child && !SkipProjectDirs.Contains(child.Name)
                        && !child.Name.StartsWith('.')) pending.Push(child);
                }
            }
            return DevReview.None;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return DevReview.Incomplete; }
    }
}
