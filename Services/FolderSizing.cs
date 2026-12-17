namespace PurgeWin.Services;

/// Port of FolderSizing: logical bytes and newest change under a folder,
/// skipping reparse points so a junction can never inflate or redirect a size.
public static class FolderSizing
{
    public static (long Bytes, DateTime LastModified) Measure(string path, CancellationToken token = default)
    {
        long total = 0;
        var newest = DateTime.MinValue;
        try
        {
            var root = new DirectoryInfo(path);
            token.ThrowIfCancellationRequested();
            if (!ScanFiles.CanWalkRoot(path)) return (0, newest);
            newest = root.LastWriteTime;
            var stack = new Stack<DirectoryInfo>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                var current = stack.Pop();
                foreach (var entry in ScanFiles.Entries(current, token, skip: 0))
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        if (entry is FileInfo file)
                        {
                            total += file.Length;
                            if (file.LastWriteTime > newest) newest = file.LastWriteTime;
                        }
                        else if (entry is DirectoryInfo sub) stack.Push(sub);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { /* unreadable folders measure what was read */ }
        return (total, newest);
    }

    public static long MeasureEntry(FileSystemInfo info, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (info is FileInfo f) return f.Length;
        return Measure(info.FullName, token).Bytes;
    }

    /// A folder's own timestamp ignores edits deep inside it, so the age of a
    /// folder is the newest change of any entry below it. Unlike sizing, an
    /// unreadable entry throws: callers then keep the folder instead of guessing.
    public static DateTime NewestChange(FileSystemInfo info, CancellationToken token = default)
    {
        var newest = Stamp(info);
        if (info is not DirectoryInfo folder) return newest;
        // .NET does not recurse into junctions or symbolic links.
        foreach (var entry in folder.EnumerateFileSystemInfos("*", new EnumerationOptions
                     { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false }))
        {
            token.ThrowIfCancellationRequested();
            if (Stamp(entry) > newest) newest = Stamp(entry);
        }
        return newest;
    }

    // A file copied or extracted today keeps its old write time: its creation time is new.
    private static DateTime Stamp(FileSystemInfo info) =>
        info.CreationTime > info.LastWriteTime ? info.CreationTime : info.LastWriteTime;

    /// Children of a "contents" location older than the entry's minimum age.
    public static IEnumerable<FileSystemInfo> AgedChildren(string root, int minAgeHours, CancellationToken token = default)
    {
        var cutoff = DateTime.Now.AddHours(-minAgeHours);
        token.ThrowIfCancellationRequested();
        if (!ScanFiles.CanWalkRoot(root)) yield break;
        // Cleanup may move children during iteration, so retain a snapshot.
        var children = ScanFiles.Entries(new DirectoryInfo(root), token).ToList();
        foreach (var child in children)
        {
            token.ThrowIfCancellationRequested();
            if (minAgeHours <= 0) { yield return child; continue; }
            DateTime modified;
            try { modified = NewestChange(child, token); }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }
            if (modified < cutoff) yield return child;
        }
    }
}
