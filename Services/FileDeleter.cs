using PurgeWin.Models;
using PurgeWin.Utilities;

namespace PurgeWin.Services;

/// Port of FileDeleter: every cache target passes DeletionSafetyPolicy.Evaluate,
/// and user-selected items (Dev Tools, Large Files, Uninstaller leftovers) pass
/// protected-root and reparse-point checks right before moving to Recycle Bin.
public static class FileDeleter
{
    public static Task<CleanOutcome> CleanAsync(IEnumerable<CacheItem> items, IProgress<string>? progress = null,
        PathScope? scope = null, IReadOnlySet<string>? approvedPaths = null, CancellationToken token = default) =>
        Task.Run(() => CleanCaches(items.ToList(), progress, scope, approvedPaths, token));

    public static Task<CleanOutcome> CleanPathsAsync(IEnumerable<(string Title, string Path)> targets, IProgress<string>? progress = null,
        PathScope? scope = null, IReadOnlyDictionary<string, string>? duplicateKeepers = null,
        IReadOnlyDictionary<string, DevItem>? devTargets = null, CancellationToken token = default,
        IReadOnlyDictionary<string, ScanStamp>? scanned = null) =>
        Task.Run(() => CleanDirectPaths(targets.ToList(), progress, scope, duplicateKeepers, devTargets, token, scanned));

    private static CleanOutcome CleanCaches(List<CacheItem> items, IProgress<string>? progress, PathScope? scope,
        IReadOnlySet<string>? approvedPaths, CancellationToken token)
    {
        var moved = new List<string>();
        var failures = new List<CleanFailure>();
        long freed = 0;

        foreach (var item in items)
        {
            if (token.IsCancellationRequested) break;
            progress?.Report(item.Title);
            // One clear reason instead of an "access denied" for every file inside.
            if (item.Entry.NeedsAdmin && !StartupManagerService.IsElevated)
            {
                failures.Add(new(item.Title, Loc.T("Nécessite les droits administrateur : relancez Purge en tant qu’administrateur",
                    "Requires administrator rights: run Purge as administrator")));
                continue;
            }
            foreach (var target in Targets(item))
            {
                if (token.IsCancellationRequested) break;
                if (approvedPaths != null && !approvedPaths.Contains(target.FullName)) continue;
                if (scope?.CanDelete(target.FullName) == false)
                {
                    failures.Add(new(target.FullName, Loc.T("Hors du disque sélectionné ou chemin exclu", "Outside selected disk or excluded")));
                    continue;
                }
                var decision = DeletionSafetyPolicy.Evaluate(target.FullName, item.Entry);
                if (decision == DeletionDecision.Missing) continue;
                if (decision != DeletionDecision.Allowed)
                {
                    if (decision != DeletionDecision.TooYoung)
                        failures.Add(new CleanFailure(target.FullName, DeletionSafetyPolicy.Describe(decision)));
                    continue;
                }
                MoveOne(target, ref freed, moved, failures, token: token);
            }
        }
        return new CleanOutcome(freed, moved.Count, moved, failures);
    }

    private static CleanOutcome CleanDirectPaths(List<(string Title, string Path)> targets, IProgress<string>? progress,
        PathScope? scope, IReadOnlyDictionary<string, string>? duplicateKeepers, IReadOnlyDictionary<string, DevItem>? devTargets,
        CancellationToken token, IReadOnlyDictionary<string, ScanStamp>? scanned)
    {
        var moved = new List<string>();
        var failures = new List<CleanFailure>();
        long freed = 0;

        foreach (var (title, rawPath) in targets)
        {
            if (token.IsCancellationRequested) break;
            progress?.Report(title);
            var full = DeletionSafetyPolicy.NormalizeTarget(rawPath);
            if (full is null)
            {
                failures.Add(new CleanFailure(rawPath, Loc.T("Chemin invalide", "Invalid path")));
                continue;
            }

            if (!File.Exists(full) && !Directory.Exists(full)) continue;
            // A file replaced since the scan (same name, new content) is never the one the user reviewed.
            if (scanned?.TryGetValue(full, out var stamp) == true && File.Exists(full) && !stamp.Matches(new FileInfo(full)))
            {
                failures.Add(new(full, Loc.T("Modifié depuis l’analyse. Relancez l’analyse.", "Changed since the scan. Scan again.")));
                continue;
            }
            if (scope?.CanDelete(full) == false)
            {
                failures.Add(new(full, Loc.T("Hors du disque sélectionné ou chemin exclu", "Outside selected disk or excluded")));
                continue;
            }
            if (DeletionSafetyPolicy.IsProtected(full) || DeletionSafetyPolicy.IsSystemPath(full)
                || full.Count(c => c == '\\') < 2)
            {
                failures.Add(new CleanFailure(full, Loc.T("Ignoré par sécurité : emplacement protégé", "Skipped for safety: protected location")));
                continue;
            }
            if (PathExpander.IsReparsePoint(full) || PathExpander.HasReparsePointAncestor(full))
            {
                failures.Add(new CleanFailure(full, Loc.T("Ignoré par sécurité : lien ou jonction", "Skipped for safety: symlink or junction")));
                continue;
            }
            if (OllamaInventory.IsManaged(full))
            {
                failures.Add(new(full, Loc.T("Sélectionnez le modèle dans Modèles IA.", "Select the model under AI Models.")));
                continue;
            }
            if (!ChromeModels.CanRecycle(full))
            {
                failures.Add(new(full, Loc.T("Fermez Chrome et vérifiez que le modèle est inutilisé.",
                    "Quit Chrome and check that the model is not in use.")));
                continue;
            }
            if (duplicateKeepers?.TryGetValue(full, out var keeper) == true
                && (string.IsNullOrEmpty(keeper) || !DuplicateFileVerifier.AreIdentical(full, keeper)))
            {
                failures.Add(new CleanFailure(full, Loc.T("Doublon non confirmé : copie à conserver absente ou modifiée", "Duplicate not verified: keeper missing or changed")));
                continue;
            }
            FileSystemInfo info = Directory.Exists(full) ? new DirectoryInfo(full) : new FileInfo(full);
            MoveOne(info, ref freed, moved, failures, devTargets, token);
        }
        return new CleanOutcome(freed, moved.Count, moved, failures);
    }

    private static void MoveOne(FileSystemInfo target, ref long freed, List<string> moved, List<CleanFailure> failures,
        IReadOnlyDictionary<string, DevItem>? devTargets = null, CancellationToken token = default)
    {
        try
        {
            var size = FolderSizing.MeasureEntry(target);
            if (devTargets != null && (!devTargets.TryGetValue(target.FullName, out var dev)
                || !DevScanner.CanCleanNow(dev, target.FullName, moved)))
            {
                failures.Add(new(target.FullName, Loc.T("Projet verrouillé ou modifié. Relancez l’analyse.",
                    "Project locked or changed. Scan again.")));
                return;
            }
            if (token.IsCancellationRequested) return;
            var error = RecycleBin.MoveToRecycleBin(target.FullName, size);
            if (error is null)
            {
                freed += size;
                moved.Add(target.FullName);
            }
            else failures.Add(new CleanFailure(target.FullName, error));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            failures.Add(new CleanFailure(target.FullName, ex.Message));
        }
    }

    internal static CleanOutcome CleanOllama(OllamaModel[] models, PathScope scope, IProgress<string> progress)
    {
        var moved = new List<string>();
        var failures = new List<CleanFailure>();
        long freed = 0;
        var running = System.Diagnostics.Process.GetProcessesByName("ollama");
        foreach (var process in running) process.Dispose();
        if (running.Length > 0)
            return new(0, 0, [], models.Select(m => new CleanFailure(m.Manifest,
                Loc.T("Quittez Ollama avant le nettoyage.", "Quit Ollama before cleaning."))).ToList());
        var inventory = OllamaInventory.Read(OllamaInventory.Root, scope, default);
        foreach (var model in models)
        {
            progress.Report(model.Name);
            if (!OllamaInventory.Matches(model, inventory) || model.Paths.Any(p => !scope.CanDelete(p)
                || DeletionSafetyPolicy.IsProtected(p) || DeletionSafetyPolicy.IsSystemPath(p)
                || PathExpander.HasReparsePointAncestor(p) || PathExpander.IsReparsePoint(p)))
            {
                failures.Add(new(model.Manifest, Loc.T("Modèle modifié. Relancez l’analyse.", "Model changed. Scan again.")));
                continue;
            }
            try
            {
                foreach (var path in model.Paths)
                {
                    using var probe = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
                }
                if (ScanFiles.Hash(model.Manifest, new FileInfo(model.Manifest).Length, false, default) != model.Fingerprint)
                    throw new IOException(Loc.T("Modèle modifié.", "Model changed."));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failures.Add(new(model.Manifest, ex.Message));
                continue;
            }
            MoveOne(new FileInfo(model.Manifest), ref freed, moved, failures);
            if (!moved.Contains(model.Manifest, StringComparer.OrdinalIgnoreCase)) continue;
            foreach (var path in model.Exclusive)
                MoveOne(new FileInfo(path), ref freed, moved, failures);
        }
        return new(freed, moved.Count, moved, failures);
    }

    internal static IEnumerable<FileSystemInfo> Targets(CacheItem item)
    {
        foreach (var path in item.Paths)
        {
            if (item.Entry.CleanMode == CleanMode.Contents)
            {
                foreach (var child in FolderSizing.AgedChildren(path, item.Entry.MinAgeHours)) yield return child;
            }
            else if (Directory.Exists(path))
            {
                yield return new DirectoryInfo(path);
            }
        }
    }

}
