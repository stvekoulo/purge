using Avalonia.Platform.Storage;
using Avalonia.Threading;
using PurgeWin.Services;

namespace Purge.Linux;

static class LinuxMover
{
    /// The copy is complete and flushed before it takes its final name: a full disk
    /// never leaves half a file, and an existing file is never overwritten.
    public static string CopyUnique(string sourcePath, string destFolder)
    {
        var source = new FileInfo(sourcePath);
        if (!source.Exists || PathExpander.IsReparsePoint(sourcePath) || PathExpander.HasReparsePointAncestor(sourcePath))
            throw new IOException(sourcePath);
        using var locked = source.Open(FileMode.Open, FileAccess.Read, FileShare.Read);
        var part = Path.Combine(destFolder, ".purge-" + Guid.NewGuid() + ".part");
        try
        {
            File.Copy(sourcePath, part);
            // The copy keeps the source's mode, possibly read-only. Linux can flush it anyway.
            using (var output = File.OpenHandle(part, FileMode.Open, OperatingSystem.IsLinux() ? FileAccess.Read : FileAccess.ReadWrite))
                RandomAccess.FlushToDisk(output);
            for (int n = 1; n <= 1000; n++)
            {
                string name = n == 1 ? source.Name : $"{Path.GetFileNameWithoutExtension(source.Name)} ({n}){source.Extension}";
                var target = Path.Combine(destFolder, name);
                if (Path.Exists(target)) continue;
                try { File.Move(part, target, overwrite: false); return target; }
                catch (IOException) when (Path.Exists(target)) { }
            }
            throw new IOException(destFolder);
        }
        finally { if (File.Exists(part)) File.Delete(part); }
    }

    /// Copy, compare, then trash the original. Whatever fails leaves the original alone, without a stray copy.
    public static async Task<HashSet<Item>> MoveAll(string home, Item[] batch, string dest, IReadOnlyList<string> excluded,
        Action<int> progress, CancellationToken token)
    {
        var moved = new HashSet<Item>();
        int done = 0;
        foreach (var item in batch)
        {
            if (token.IsCancellationRequested) break;
            string? copy = null;
            try
            {
                if (Trash.Valid(home, item, excluded))
                {
                    copy = CopyUnique(item.Path, dest);
                    if (DuplicateFileVerifier.AreIdentical(item.Path, copy) && await Trash.Move(home, item, excluded)) moved.Add(item);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            try { if (copy != null && !moved.Contains(item) && File.Exists(item.Path)) File.Delete(copy); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            progress(++done);
        }
        return moved;
    }
}

sealed partial class Shell
{
    CancellationTokenSource? moving;

    /// One batch: Stop button, live progress, then the same list without what moved.
    async Task RunMoves(string label, Item[] batch, string outcome, Func<Action<int>, CancellationToken, Task<HashSet<Item>>> work)
    {
        using var stop = moving = new();
        status = label + "…"; Paint();
        void Progress(int done) => Dispatcher.UIThread.Post(() =>
        {
            if (moving != stop) return;
            status = $"{label} · {done}/{batch.Length}";
            if (statusLine != null) statusLine.Text = status;
        });
        try
        {
            var moved = await Task.Run(() => work(Progress, stop.Token));
            long bytes = moved.Sum(x => x.Size);
            status = $"{moved.Count}/{batch.Length} · {SizeOf(bytes)} {outcome}"
                + (stop.IsCancellationRequested ? T(" · arrêté", " · stopped") : moved.Count == batch.Length ? ""
                    : T(" · le reste a changé, est ouvert ou protégé", " · the rest changed, is open or is protected"));
            if (moved.Count > 0) settings.Record(moved.Count, bytes, status);
            scan = scan?.Without(moved);
            selected.Clear();
        }
        catch (Exception e) { status = T("Déplacement interrompu : ", "Move interrupted: ") + e.Message; }
        finally { moving = null; Save(); }
    }

    async Task MoveSelectedAsync()
    {
        var batch = selected.Where(x => x.Page == Page.Large && x.Eligible && !x.IsDir && x.Ollama == null).ToArray();
        if (batch.Length == 0 || busy || Program.Capture != null || scan == null) return;
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            { AllowMultiple = false, Title = T("Choisir le dossier de destination", "Choose destination folder") });
        if (picked.Count != 1 || picked[0].TryGetLocalPath() is not string dest) return;
        dest = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dest));
        if (!ScanFiles.CanWalkRoot(dest) || batch.Any(x => Path.GetDirectoryName(x.Path) == dest))
        {
            status = T("Choisissez un autre dossier accessible en écriture.", "Choose a different writable folder."); Paint(); return;
        }
        long total = batch.Sum(x => x.Size);
        if (FreeSpace(dest) is { } free && free < total)
        {
            status = T($"Espace insuffisant : {SizeOf(total)} à copier, {SizeOf(free)} libres.", $"Not enough space: {SizeOf(total)} to copy, {SizeOf(free)} free.");
            Paint(); return;
        }
        string s = S(batch.Length);
        if (!await Ask(T($"Déplacer {batch.Length} fichier{s} · {SizeOf(total)}", $"Move {batch.Length} file{s} · {SizeOf(total)}"),
            dest + "\n\n" + T("Chaque copie est vérifiée octet par octet avant d’envoyer l’original à la corbeille.", "Each copy is verified byte-for-byte before moving the original to Trash."),
            T("Déplacer", "Move"))) return;
        await RunMoves(T("Déplacement vérifié", "Verified move"), batch, T("vers ", "to ") + Path.GetFileName(dest),
            (progress, token) => LinuxMover.MoveAll(home, batch, dest, settings.ExcludedPaths, progress, token));
    }

    static long? FreeSpace(string folder)
    {
        try { return new DriveInfo(folder).AvailableFreeSpace; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    async Task Confirm()
    {
        if (selected.Count == 0 || busy || Program.Capture != null || scan == null) return;
        if (!scan.Rows.ToHashSet().IsSupersetOf(selected)) return;
        var open = OperatingSystem.IsLinux() ? RunningApps.Busy(selected.Select(RunningApps.CacheId).OfType<string>()) : [];
        bool ollama = selected.Any(x => x.Ollama != null) && DevAndAi.IsOllamaRunning();
        var inUse = selected.Where(x => x.Ollama != null ? ollama : RunningApps.CacheId(x) is { } id && open.Contains(id)).ToHashSet();
        var skipped = inUse.Select(x => x.Title).Distinct().ToArray();
        var batch = selected.Except(inUse).ToArray();
        if (batch.Length == 0)
        {
            status = T("Fermez d’abord : ", "Close first: ") + string.Join(", ", skipped); Paint(); return;
        }
        if (!await ReviewAsync(batch, skipped)) return;
        await RunMoves(T("Déplacement", "Moving"), batch, T("dans la corbeille", "in Trash"),
            (progress, token) => Trash.MoveAll(home, batch, settings.ExcludedPaths, progress, token));
    }
}
