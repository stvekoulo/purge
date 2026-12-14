using PurgeWin.Services;

namespace Purge.Linux;

enum Page { Home, Cache, Dev, Large, Duplicates, Apps, Startup, Settings, About }
record Item(Page Page, string Title, string Path, long Size, DateTime Modified,
    UnixFile Id = default, string? Keeper = null, bool Eligible = false, bool Disabled = false);
record Inventory(List<Item> Rows, long Capacity, long Free, int Skipped)
{
    public Dictionary<string,long> Folders {get;init;} = new();
}

sealed class Scanner(string home, long minimum, int days, bool system = true, string? scope = null)
{
    static readonly string[] CacheNames = ["thumbnails", "pip/http-v2", "mesa_shader_cache",
        "fontconfig", "google-chrome/Default/Cache/Cache_Data", "chromium/Default/Cache/Cache_Data",
        "mozilla/firefox", "go-build"];
    static readonly string[] Projects = ["node_modules", "target", ".next", "__pycache__", ".gradle", "bin", "obj"];
    readonly DesktopPaths paths = new(home, system);
    readonly HashSet<(Page, string)> launchers = [];
    readonly List<Item> rows = [];
    readonly List<Item> candidates = [];
    int skipped;
    readonly Dictionary<string,long> folders = new(StringComparer.Ordinal);
    void AddSize(string path,long bytes)
    {
        for(string? dir=path; dir!=null && dir!=(scope??home); dir=Path.GetDirectoryName(dir))
            folders[dir]=folders.GetValueOrDefault(dir)+bytes;
    }

    internal static bool ScopeAllowed(string home,string folder)
    {
        if(PathScope.Normalize(folder)!=folder || !ScanFiles.CanWalkRoot(folder)) return false;
        if(folder.StartsWith(home+Path.DirectorySeparatorChar,StringComparison.Ordinal))
        {
            var parts=Path.GetRelativePath(home,folder).Split(Path.DirectorySeparatorChar);
            var dirs=new DesktopPaths(home,true);
            for(string? p=folder;p!=null && p!=home;p=Path.GetDirectoryName(p))
                if(dirs.Reserved(p))return false;
            return !parts.Any(p=>p.StartsWith('.') || p is "snap" or "Dropbox" or "Nextcloud" or "OneDrive");
        }
        return OperatingSystem.IsLinux() && (folder.StartsWith("/media/") || folder.StartsWith("/run/media/") || folder.StartsWith("/mnt/"));
    }

    public Inventory Run(CancellationToken token)
    {
        var selectedRoot=scope??home;
        if (scope!=null && !ScopeAllowed(home,scope)) throw new IOException(scope);
        if (!ScanFiles.CanWalkRoot(selectedRoot) || !UnixFile.TryRead(selectedRoot, out var root))
            throw new IOException(home);
        var disk = DriveInfo.GetDrives().Where(d => (selectedRoot == d.Name || selectedRoot.StartsWith(
            Path.EndsInDirectorySeparator(d.Name) ? d.Name : d.Name + Path.DirectorySeparatorChar, StringComparison.Ordinal)) && d.IsReady)
            .OrderByDescending(d => d.Name.Length).FirstOrDefault();
        if(scope!=null) Walk(scope,null,root,token);
        else
        {
        foreach (var name in CacheNames)
        {
            var dir = Path.Combine(paths.Cache, name);
            if (paths.UnderHome(dir) && ScanFiles.CanWalkRoot(dir)) Walk(dir, name, root, token);
        }
        foreach (var (dir, label) in paths.Sandboxes(token))
            if (ScanFiles.CanWalkRoot(dir)) Walk(dir, label, root, token);
        foreach (var entry in ScanFiles.Entries(new(home), token))
        {
            if (paths.Reserved(entry.FullName) || entry.Name.StartsWith('.') || entry.Name is "Dropbox" or "OneDrive" or "Nextcloud" or "snap") continue;
            if (entry is DirectoryInfo) Walk(entry.FullName, null, root, token);
            else if (entry is FileInfo file) Record(file, null, root, token);
        }
        }
        foreach (var group in candidates.GroupBy(x => x.Size).Where(g => g.Count() > 1))
        {
            foreach (var sample in group.GroupBy(x => ScanFiles.Hash(x.Path, x.Size, true, token))
                         .Where(g => g.Key != null && g.Count() > 1))
            foreach (var same in sample.GroupBy(x => ScanFiles.Hash(x.Path, x.Size, false, token))
                         .Where(g => g.Key != null && g.Count() > 1))
            {
                var keeper = same.OrderBy(x => x.Modified).ThenBy(x => x.Path, StringComparer.Ordinal).First();
                foreach (var copy in same.Where(x => x != keeper))
                    rows.Add(copy with { Page = Page.Duplicates, Keeper = keeper.Path, Eligible = true });
            }
        }
        // Duplicate groups are handled only in the dedicated view, including the retained copy.
        var locked = rows.Where(x => x.Keeper != null).SelectMany(x => new[]{ x.Path, x.Keeper! }).ToHashSet();
        var copies = rows.Where(x => x.Keeper != null).Select(x => x.Path).ToHashSet();
        rows.RemoveAll(x => x.Page == Page.Large && copies.Contains(x.Path));
        for (int i = 0; i < rows.Count; i++)
            if (rows[i].Page == Page.Large && locked.Contains(rows[i].Path)) rows[i] = rows[i] with { Eligible = false };
        if(scope!=null && !paths.UnderHome(scope))
            for(int i=0;i<rows.Count;i++) rows[i]=rows[i] with { Eligible=false };
        foreach (var (dir, page) in paths.Launchers()) DesktopFiles(dir, page, token);
        return new(rows.OrderByDescending(x => x.Size).ToList(), disk?.TotalSize ?? 0,
            disk?.AvailableFreeSpace ?? 0, skipped) { Folders=folders };
    }

    void DesktopFiles(string dir, Page page, CancellationToken token)
    {
        if (!ScanFiles.CanWalkRoot(dir)) return;
        foreach (var f in DesktopPaths.Shortcuts(dir, token))
        {
            if (f.Extension != ".desktop" || f.Length > 512000 || !launchers.Add((page, f.Name))) continue;
            try
            {
                var lines = File.ReadLines(f.FullName).SkipWhile(l => l != "[Desktop Entry]").Skip(1)
                    .TakeWhile(l => !l.StartsWith('[')).ToArray();
                var name = lines.FirstOrDefault(l => l.StartsWith("Name="))?[5..];
                if (!string.IsNullOrWhiteSpace(name) && (page==Page.Startup || (!lines.Contains("Hidden=true") && !lines.Contains("NoDisplay=true"))))
                    rows.Add(new(page, name, f.FullName, 0, f.LastWriteTimeUtc, Disabled:page==Page.Startup && (lines.Contains("Hidden=true") || lines.Contains("X-GNOME-Autostart-enabled=false"))));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { skipped++; }
        }
    }

    void Walk(string path, string? label, UnixFile root, CancellationToken token)
    {
        var stack = new Stack<string>();
        stack.Push(path);
        while (stack.TryPop(out var dir))
        {
            token.ThrowIfCancellationRequested();
            if (!UnixFile.TryRead(dir, out var info) || info.Mount != root.Mount ||
                !ScanFiles.CanWalkRoot(dir)) { skipped++; continue; }
            foreach (var e in ScanFiles.Entries(new(dir), token, skip: 0))
            {
                if (label == null && paths.Reserved(e.FullName)) continue;
                if (e is FileInfo file) { Record(file, label, root, token); continue; }
                if (label == null && Projects.Contains(e.Name) && IsArtifact(e))
                {
                    if(!UnixFile.TryRead(e.FullName,out var mount) || mount.Mount!=root.Mount) continue;
                    var size = FolderSizing.Measure(e.FullName, token);
                    AddSize(e.FullName,size.Bytes);
                    folders[scope??home]=folders.GetValueOrDefault(scope??home)+size.Bytes;
                    if (size.Bytes > 0) rows.Add(new(Page.Dev, Path.GetFileName(dir) + "  /  " + e.Name, e.FullName,
                        size.Bytes, size.LastModified.ToUniversalTime()));
                }
                else if (label != null || !e.Name.StartsWith('.')) stack.Push(e.FullName);
            }
        }
    }

    static bool IsArtifact(FileSystemInfo entry)
    {
        var parent = Path.GetDirectoryName(entry.FullName)!;
        return entry.Name switch
        {
            "target" => File.Exists(Path.Combine(parent, "Cargo.toml")),
            "bin" or "obj" => File.Exists(Path.Combine(parent, "project.json")) ||
                ScanFiles.Entries(new(parent), default).Any(f => f.Extension is ".csproj" or ".fsproj"),
            ".next" or "node_modules" => File.Exists(Path.Combine(parent, "package.json")),
            _ => true
        };
    }

    void Record(FileInfo file, string? label, UnixFile root, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!UnixFile.TryRead(file.FullName, out var id) || id.Mount != root.Mount ||
            (OperatingSystem.IsLinux() && (id.Links != 1 || id.Owner != UnixFile.geteuid()))) return;
        var path = file.FullName;
        if (file.DirectoryName!=null)
        {
            AddSize(file.DirectoryName,file.Length);
            var rootPath=scope??home;
            folders[rootPath]=folders.GetValueOrDefault(rootPath)+file.Length;
        }
        if (label != null)
        {
            if (label == "mozilla/firefox" && !path.Contains("/cache2/entries/")) return;
            if (file.Length > 0 && file.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-days))
                rows.Add(new(Page.Cache, label, path, file.Length, file.LastWriteTimeUtc, id, Eligible:!label.StartsWith("Snap ·") && !label.StartsWith("Flatpak ·")));
            return;
        }
        if (file.Name.StartsWith('.') || file.Length < Math.Min(minimum, 1024 * 1024)) return;
        var item = new Item(Page.Large, file.Name, path, file.Length, file.LastWriteTimeUtc, id, Eligible:true);
        candidates.Add(item);
        if (file.Length >= minimum) rows.Add(item);
    }
}
