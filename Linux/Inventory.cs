using PurgeWin.Services;

namespace Purge.Linux;

enum Page { Home, Cache, Dev, Large, Duplicates, Apps, Startup, Settings, About }

record Item(
    Page Page,
    string Title,
    string Path,
    long Size,
    DateTime Modified,
    UnixFile Id = default,
    string? Keeper = null,
    bool Eligible = false,
    bool Disabled = false,
    string? Detail = null,
    LargeKind Kind = LargeKind.Other,
    bool IsDir = false,
    string? ProjectRoot = null,
    string? IconPath = null,
    string? GroupId = null,
    OllamaEntry? Ollama = null,
    bool Safe = true);

record Inventory(List<Item> Rows, long Capacity, long Free, int Skipped, long TrashBytes = 0, int TrashCount = 0)
{
    public Dictionary<string, long> Folders { get; init; } = new();

    public bool SwapKeeper(Item chosen)
    {
        if (chosen.Page != Page.Duplicates || chosen.GroupId == null || chosen.Keeper == null) return false;
        int chosenIdx = Rows.IndexOf(chosen);
        int keeperIdx = Rows.FindIndex(x => x.Page == Page.Large && x.Path == chosen.Keeper);
        if (chosenIdx < 0 || keeperIdx < 0) return false;

        var oldKeeper = Rows[keeperIdx];
        Rows[keeperIdx] = oldKeeper with { Page = Page.Duplicates, Keeper = chosen.Path, Eligible = true, GroupId = chosen.GroupId };
        Rows[chosenIdx] = chosen with { Page = Page.Large, Keeper = null, Eligible = false, GroupId = null };
        for (int i = 0; i < Rows.Count; i++)
        {
            if (Rows[i].Page == Page.Duplicates && Rows[i].GroupId == chosen.GroupId && i != keeperIdx)
                Rows[i] = Rows[i] with { Keeper = chosen.Path };
        }
        return true;
    }
}

sealed class Scanner(
    string home,
    long minimum,
    int days,
    bool system = true,
    string? scope = null,
    IReadOnlyList<string>? excluded = null,
    bool french = true,
    Action<string>? onProgress = null)
{
    readonly DesktopPaths paths = new(home, system);
    readonly IReadOnlyList<string> exclusions = (excluded ?? [])
        .Where(Path.IsPathFullyQualified)
        .Select(p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)))
        .Distinct(StringComparer.Ordinal).ToArray();
    readonly HashSet<(Page, string)> launchers = [];
    readonly List<Item> rows = [];
    readonly List<Item> candidates = [];
    readonly HashSet<string> seenCacheFiles = new(StringComparer.Ordinal);
    int skipped;
    readonly Dictionary<string, long> folders = new(StringComparer.Ordinal);

    void AddSize(string path, long bytes)
    {
        for (string? dir = path; dir != null && dir != (scope ?? home); dir = Path.GetDirectoryName(dir))
            folders[dir] = folders.GetValueOrDefault(dir) + bytes;
    }

    internal static bool ScopeAllowed(string home, string folder)
    {
        if (PathScope.Normalize(folder) != folder || !ScanFiles.CanWalkRoot(folder)) return false;
        if (Trash.IsUnder(folder, home))
        {
            var parts = Path.GetRelativePath(home, folder).Split(Path.DirectorySeparatorChar);
            var dirs = new DesktopPaths(home, true);
            for (string? p = folder; p != null && p != home; p = Path.GetDirectoryName(p))
                if (dirs.Reserved(p)) return false;
            return !parts.Any(p => p.StartsWith('.') || p is "snap" or "Dropbox" or "Nextcloud" or "OneDrive");
        }
        return OperatingSystem.IsLinux() && (folder.StartsWith("/media/") || folder.StartsWith("/run/media/") || folder.StartsWith("/mnt/"));
    }

    public Inventory Run(CancellationToken token)
    {
        var selectedRoot = scope ?? home;
        if (scope != null && !ScopeAllowed(home, scope)) throw new IOException(scope);
        if (!ScanFiles.CanWalkRoot(selectedRoot) || !UnixFile.TryRead(selectedRoot, out var root))
            throw new IOException(home);
        var disk = DriveInfo.GetDrives().Where(d => (selectedRoot == d.Name || selectedRoot.StartsWith(
            Path.EndsInDirectorySeparator(d.Name) ? d.Name : d.Name + Path.DirectorySeparatorChar, StringComparison.Ordinal)) && d.IsReady)
            .OrderByDescending(d => d.Name.Length).FirstOrDefault();

        if (scope != null)
        {
            onProgress?.Invoke(selectedRoot);
            Walk(scope, null, root, token);
        }
        else
        {
            onProgress?.Invoke(french ? "Caches d’applications…" : "App caches…");
            ScanCatalogCaches(root, token);
            var orphans = Leftovers.Scan(home, paths.Data, exclusions, french, system ? "/" : home, token).ToList();
            rows.AddRange(orphans);
            foreach (var (dir, label) in paths.Sandboxes(token))
                if (!Trash.IsExcluded(dir, exclusions) && ScanFiles.CanWalkRoot(dir) && !orphans.Any(o => Trash.IsUnder(dir, o.Path)))
                    Walk(dir, new CacheContext(label, label, french ? "Cache sandbox en lecture seule." : "Read-only sandbox cache.", false, false, null), root, token);

            onProgress?.Invoke(french ? "Dossiers personnels et projets…" : "Home folders & projects…");
            foreach (var entry in ScanFiles.Entries(new(home), token))
            {
                if (paths.Reserved(entry.FullName) || Trash.IsExcluded(entry.FullName, exclusions)
                    || entry.Name.StartsWith('.') || entry.Name is "Dropbox" or "OneDrive" or "Nextcloud" or "snap") continue;
                if (entry is DirectoryInfo) Walk(entry.FullName, null, root, token);
                else if (entry is FileInfo file) Record(file, null, root, token);
            }

            onProgress?.Invoke(french ? "Modèles IA locaux…" : "Local AI models…");
            rows.AddRange(DevAndAi.ScanAiModels(home, paths, exclusions, system, token));
        }

        onProgress?.Invoke(french ? "Détection des doublons…" : "Checking duplicates…");
        DetectDuplicates(token);

        if (scope != null && !paths.UnderHome(scope))
            for (int i = 0; i < rows.Count; i++) rows[i] = rows[i] with { Eligible = false };

        onProgress?.Invoke(french ? "Applications et démarrage…" : "Apps & startup…");
        foreach (var (dir, page) in paths.Launchers()) DesktopFiles(dir, page, token);
        var (trashBytes, trashCount) = DesktopMeta.MeasureTrash(paths.Data, token);
        return new(rows.OrderByDescending(x => x.Size).ToList(), disk?.TotalSize ?? 0,
            disk?.AvailableFreeSpace ?? 0, skipped, trashBytes, trashCount) { Folders = folders };
    }

    /// Catalog caches only, for unattended runs.
    public List<Item> Caches(CancellationToken token)
    {
        if (!UnixFile.TryRead(home, out var root)) throw new IOException(home);
        ScanCatalogCaches(root, token);
        return rows;
    }

    sealed record CacheContext(string Id, string Title, string Explain, bool Eligible, bool Safe, string? RequiredSubstring);

    void ScanCatalogCaches(UnixFile root, CancellationToken token)
    {
        foreach (var spec in LinuxCatalog.Caches)
        {
            var baseDir = LinuxCatalog.ResolveBase(paths, home, spec.Root);
            var ctx = new CacheContext(spec.Id, french ? spec.TitleFr : spec.TitleEn,
                french ? spec.ExplainFr : spec.ExplainEn, true, spec.Safe, spec.RequiredSubstring);
            foreach (var rel in spec.Paths)
            {
                var dir = Path.Combine(baseDir, rel);
                if (Trash.IsUnder(dir, home) && !Trash.IsExcluded(dir, exclusions) && ScanFiles.CanWalkRoot(dir))
                    Walk(dir, ctx, root, token);
            }
        }
    }

    void DetectDuplicates(CancellationToken token)
    {
        int groupIndex = 0;
        foreach (var group in candidates.GroupBy(x => x.Size).Where(g => g.Count() > 1))
        {
            foreach (var sample in group.GroupBy(x => ScanFiles.Hash(x.Path, x.Size, true, token))
                         .Where(g => g.Key != null && g.Count() > 1))
            foreach (var same in sample.GroupBy(x => ScanFiles.Hash(x.Path, x.Size, false, token))
                         .Where(g => g.Key != null && g.Count() > 1))
            {
                var groupId = "dup-" + (++groupIndex);
                var ordered = same.OrderBy(x => x.Modified).ThenBy(x => x.Path, StringComparer.Ordinal).ToList();
                var keeper = ordered[0];
                if (!rows.Any(r => r.Page == Page.Large && r.Path == keeper.Path))
                    rows.Add(keeper with { Eligible = false });
                foreach (var copy in ordered.Skip(1))
                    rows.Add(copy with { Page = Page.Duplicates, Keeper = keeper.Path, Eligible = true, GroupId = groupId });
            }
        }
        var locked = rows.Where(x => x.Keeper != null).SelectMany(x => new[] { x.Path, x.Keeper! }).ToHashSet(StringComparer.Ordinal);
        var copies = rows.Where(x => x.Keeper != null).Select(x => x.Path).ToHashSet(StringComparer.Ordinal);
        rows.RemoveAll(x => x.Page == Page.Large && copies.Contains(x.Path));
        for (int i = 0; i < rows.Count; i++)
            if (rows[i].Page == Page.Large && locked.Contains(rows[i].Path)) rows[i] = rows[i] with { Eligible = false };
    }

    void DesktopFiles(string dir, Page page, CancellationToken token)
    {
        if (!ScanFiles.CanWalkRoot(dir)) return;
        foreach (var f in DesktopPaths.Shortcuts(dir, token))
        {
            if (f.Extension != ".desktop" || f.Length > 512000 || !launchers.Add((page, f.Name))) continue;
            try
            {
                var allLines = File.ReadAllLines(f.FullName);
                var lines = allLines.SkipWhile(l => l != "[Desktop Entry]").Skip(1)
                    .TakeWhile(l => !l.StartsWith('[')).ToArray();
                var (name, iconName) = DesktopMeta.ParseDesktopEntry(lines, french);
                if (!string.IsNullOrWhiteSpace(name) && (page == Page.Startup || (!lines.Contains("Hidden=true") && !lines.Contains("NoDisplay=true"))))
                {
                    var iconPath = page == Page.Apps ? DesktopMeta.ResolveIconPath(iconName, paths) : null;
                    rows.Add(new(page, name, f.FullName, 0, f.LastWriteTimeUtc,
                        Disabled: page == Page.Startup && Autostart.Disabled(allLines), IconPath: iconPath));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { skipped++; }
        }
    }

    void Walk(string path, CacheContext? cache, UnixFile root, CancellationToken token)
    {
        var stack = new Stack<string>();
        stack.Push(path);
        while (stack.TryPop(out var dir))
        {
            token.ThrowIfCancellationRequested();
            if (Trash.IsExcluded(dir, exclusions) || !UnixFile.TryRead(dir, out var info) || info.Mount != root.Mount ||
                !ScanFiles.CanWalkRoot(dir)) { skipped++; continue; }
            foreach (var e in ScanFiles.Entries(new(dir), token, skip: 0))
            {
                if (Trash.IsExcluded(e.FullName, exclusions)) continue;
                if (cache == null && paths.Reserved(e.FullName)) continue;
                if (e is FileInfo file) { Record(file, cache, root, token); continue; }
                if (cache == null && DevAndAi.MatchArtifact(dir, e.Name) is { } rule)
                {
                    if (!UnixFile.TryRead(e.FullName, out var dirId) || dirId.Mount != root.Mount) continue;
                    var size = FolderSizing.Measure(e.FullName, token);
                    AddSize(e.FullName, size.Bytes);
                    folders[scope ?? home] = folders.GetValueOrDefault(scope ?? home) + size.Bytes;
                    if (size.Bytes > 0)
                    {
                        bool locked = DevAndAi.HasActiveLock(dir);
                        bool canClean = !locked && Trash.IsUnder(e.FullName, home) && !Trash.HasExcludedChild(e.FullName, exclusions);
                        string detail = locked
                            ? (french ? "Projet verrouillé (Git ou serveur actif) · Lecture seule" : "Project locked (active Git or dev server) · Read only")
                            : (french ? rule.ExplainFr : rule.ExplainEn);
                        rows.Add(new(Page.Dev, Path.GetFileName(dir) + "  /  " + e.Name, e.FullName,
                            size.Bytes, size.LastModified.ToUniversalTime(), dirId, Eligible: canClean,
                            Detail: detail, IsDir: true, ProjectRoot: dir, Safe: false));
                    }
                }
                else if (cache != null || !e.Name.StartsWith('.')) stack.Push(e.FullName);
            }
        }
    }

    void Record(FileInfo file, CacheContext? cache, UnixFile root, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (cache == null && seenCacheFiles.Contains(file.FullName)) return;
        if (!UnixFile.TryRead(file.FullName, out var id) || id.Mount != root.Mount ||
            (OperatingSystem.IsLinux() && (id.Links != 1 || id.Owner != UnixFile.geteuid()))) return;
        var path = file.FullName;
        if (file.DirectoryName != null)
        {
            AddSize(file.DirectoryName, file.Length);
            var rootPath = scope ?? home;
            folders[rootPath] = folders.GetValueOrDefault(rootPath) + file.Length;
        }
        if (cache != null)
        {
            if (cache.RequiredSubstring != null && !path.Replace('\\', '/').Contains(cache.RequiredSubstring, StringComparison.Ordinal)) return;
            if (!seenCacheFiles.Add(path)) return;
            if (file.Length > 0 && file.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-days))
                rows.Add(new(Page.Cache, cache.Title, path, file.Length, file.LastWriteTimeUtc, id,
                    Eligible: cache.Eligible, Detail: cache.Explain, Safe: cache.Safe));
            return;
        }
        if (file.Name.StartsWith('.') || file.Length < Math.Min(minimum, 1024 * 1024)) return;
        var item = new Item(Page.Large, file.Name, path, file.Length, file.LastWriteTimeUtc, id,
            Eligible: true, Kind: LinuxCatalog.ClassifyFile(path));
        candidates.Add(item);
        if (file.Length >= minimum) rows.Add(item);
    }
}
