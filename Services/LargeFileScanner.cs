using PurgeWin.Models;

namespace PurgeWin.Services;

/// Port of LargeFileScanner + ICloudDownloadPolicy (adapted to OneDrive & multi-drive).
public static class LargeFileScanner
{
    public const long MinimumBytes = 5L * 1024 * 1024; // 5 MB floor minimum threshold

    private static readonly HashSet<string> SkippedDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", ".git", ".hg", ".svn", "target", "venv", ".venv",
        "__pycache__", ".next", ".nuxt", ".gradle", "Pods", "DerivedData", "bin", "obj",
        "Windows", "Program Files", "Program Files (x86)", "ProgramData", "AppData",
        "$Recycle.Bin", "System Volume Information", "Recovery", "PerfLogs", "Config.Msi",
    };

    public static async Task<List<LargeFileItem>> ScanAsync(
        Action<LargeFileItem>? onItem, ISet<string> excluded, IReadOnlyList<string> activeDrives, CancellationToken token,
        IReadOnlyList<string>? customRoots = null)
    {
        var results = new List<LargeFileItem>();
        var scope = new PathScope(activeDrives, excluded);
        var groups = await Task.Run(() =>
        {
            bool OnActiveDrive(string p) =>
                scope.CanDelete(p);

            var roots = GetScanRoots(scope, token, customRoots);
            var oneDriveRoots = OneDriveScanner.GetSyncRoots();
            var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var (rootPath, labelFr, labelEn, maxDepth) in roots)
            {
                if (!scope.Allows(rootPath) || !ScanFiles.CanWalkRoot(rootPath)) continue;
                WalkFolder(rootPath, labelFr, labelEn, oneDriveRoots, scope, 0, maxDepth, seenFiles, item =>
                {
                    if (!scope.CanDelete(item.FullPath)) return;
                    results.Add(item);
                    onItem?.Invoke(item);
                }, token);
            }

            foreach (var aiItem in DuplicateAndAiScanner.ScanAiModels(excluded, token, scope))
            {
                if (!OnActiveDrive(aiItem.FullPath) || !seenFiles.Add(aiItem.FullPath)) continue;
                results.Add(aiItem);
                onItem?.Invoke(aiItem);
            }

            return DuplicateAndAiScanner.FindDuplicates(results, token);
        }, token);

        // The live collection can already be bound to WinUI. Raise property
        // notifications on the caller's context, after hashing on the worker.
        token.ThrowIfCancellationRequested();
        DuplicateAndAiScanner.ApplyDuplicateGroups(groups);
        return results.OrderByDescending(i => i.Bytes).ToList();
    }

    private static List<(string Path, string LabelFr, string LabelEn, int MaxDepth)> GetScanRoots(PathScope scope, CancellationToken token, IReadOnlyList<string>? customRoots)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var list = new List<(string Path, string LabelFr, string LabelEn, int MaxDepth)>
        {
            (Path.Combine(home, "Downloads"), "Téléchargements", "Downloads", 5),
            (Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Documents", "Documents", 5),
            (Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "Bureau", "Desktop", 5),
            (Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Vidéos", "Videos", 5),
            (Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "Musique", "Music", 5),
            (Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Images", "Pictures", 5),
        };

        // A custom folder may coincide with a default root. Prefer its deeper walk.
        foreach (var value in customRoots ?? [])
        {
            token.ThrowIfCancellationRequested();
            if (PathScope.Normalize(value) is not { } path || !CanAddFolder(path, scope)) continue;
            var name = Path.GetFileName(path);
            list.Insert(0, (path, name, name, 64));
        }

        var sysRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
        foreach (var drive in scope.Roots)
        {
            if (string.Equals(drive, sysRoot, StringComparison.OrdinalIgnoreCase)) continue;
            if (!scope.Allows(drive) || !ScanFiles.CanWalkRoot(drive)) continue;
            foreach (var sub in ScanFiles.Entries(new DirectoryInfo(drive), token, FileAttributes.System).OfType<DirectoryInfo>())
            {
                var name = sub.Name;
                if (name.StartsWith('$') || name.StartsWith('.') || SkippedDirs.Contains(name)) continue;
                list.Add((sub.FullName, name, name, 3));
            }
        }

        return list.Where(r => scope.Allows(r.Path))
            .DistinctBy(r => r.Path.TrimEnd('\\'), StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    internal static bool CanAddFolder(string path, PathScope scope)
    {
        if (!scope.Allows(path) || !ScanFiles.CanWalkRoot(path)) return false;
        var directory = new DirectoryInfo(path);
        if (directory.Parent is null) return false;
        for (var node = directory; node.Parent != null; node = node.Parent)
            if (SkippedDirs.Contains(node.Name) || node.Name.StartsWith('$') || node.Name.StartsWith('.')) return false;
        return true;
    }

    private static void WalkFolder(
        string folder, string rootLabelFr, string rootLabelEn, IReadOnlyList<string> oneDriveRoots, PathScope scope,
        int depth, int maxDepth, ISet<string> seenFiles, Action<LargeFileItem> emit, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (depth > maxDepth || OllamaInventory.IsManaged(folder)) return;
        foreach (var entry in ScanFiles.Entries(new DirectoryInfo(folder), token, FileAttributes.System))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (entry is DirectoryInfo subDir)
                {
                    if (depth >= maxDepth || subDir.Name.StartsWith('.') || subDir.Name.StartsWith('$') || SkippedDirs.Contains(subDir.Name)
                        || !scope.Allows(subDir.FullName)) continue;
                    WalkFolder(subDir.FullName, rootLabelFr, rootLabelEn, oneDriveRoots, scope, depth + 1, maxDepth, seenFiles, emit, token);
                }
                else if (entry is FileInfo file)
                {
                    if (file.Length < MinimumBytes || !seenFiles.Add(file.FullName)) continue;
                    var ext = file.Extension;
                    var category = OneDriveScanner.CategorizeExtension(ext);
                    if (category == LargeFileCategory.VirtualMachine)
                    {
                        // Avoid offering virtual disks held open by a running VM.
                        using var probe = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.None);
                    }
                    var (specialLabelFr, specialLabelEn, specialExplainFr, specialExplainEn) = InspectSpecialFile(ext, file.FullName, file.LastWriteTime);
                    var isOneDrive = oneDriveRoots.Any(root => PathScope.IsWithin(file.FullName, root)) || PathExpander.IsCloudPlaceholder(file.FullName);

                    emit(new LargeFileItem
                    {
                        FullPath = file.FullName,
                        Name = file.Name,
                        FolderDisplay = $"{rootLabelFr} ({Path.GetDirectoryName(file.FullName)})",
                        FolderDisplayEn = $"{rootLabelEn} ({Path.GetDirectoryName(file.FullName)})",
                        Bytes = file.Length,
                        LastModified = file.LastWriteTime,
                        Category = category,
                        SpecialLabel = specialLabelFr,
                        SpecialLabelEn = specialLabelEn,
                        SpecialExplanation = specialExplainFr,
                        SpecialExplanationEn = specialExplainEn,
                        IsOneDriveSynced = isOneDrive,
                    });
                }
            }
            catch (IOException) { /* File changed or was removed during the scan. */ }
            catch (UnauthorizedAccessException) { /* Skip an inaccessible entry. */ }
        }
    }

    private static (string? LabelFr, string? LabelEn, string? ExplainFr, string? ExplainEn) InspectSpecialFile(
        string ext, string fullPath, DateTime lastModified) =>
        ext.ToLowerInvariant() switch
        {
            ".crdownload" or ".part" or ".partial" => (
                "Téléchargement inachevé", "Unfinished download",
                "Fichier d'un téléchargement interrompu par le navigateur.", "Partial file from an interrupted browser download."),
            ".iso" or ".wim" or ".img" => (
                "Image d'installation", "Installer disk image",
                "Image disque volumineuse, souvent inutile après l'installation.", "Large disk image, often unneeded after installation."),
            ".vhdx" or ".vhd" or ".vmdk" or ".vdi" => (
                "Disque de machine virtuelle", "Virtual machine disk",
                "Disque virtuel Hyper-V, VMware ou VirtualBox.", "Virtual disk for Hyper-V, VMware, or VirtualBox."),
            ".exe" or ".msi" or ".msix" when fullPath.Contains("\\Downloads\\", StringComparison.OrdinalIgnoreCase)
                && lastModified < DateTime.Now.AddDays(-30) => (
                "Ancien installeur", "Old installer",
                "Programme d'installation téléchargé il y a plus de 30 jours.", "Installer package downloaded over 30 days ago."),
            _ => (null, null, null, null),
        };

}
