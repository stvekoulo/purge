using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using PurgeWin.Models;
using PurgeWin.Services;
using PurgeWin.Utilities;

namespace PurgeWin.ViewModels;

public sealed partial class PurgeStore
{
    [ObservableProperty] public partial CleanOutcome? LastCleanOutcome { get; set; }
    [ObservableProperty] public partial bool ShowCelebration { get; set; }
    private bool CanClean => !IsScanning && !IsCleaning && HasActiveDrives;
    private CancellationTokenSource? _cleanCts;

    /// False for one-shot Windows operations (empty or restore the Recycle Bin): they cannot be interrupted.
    public bool CanCancelClean => IsCleaning && _cleanCts is { IsCancellationRequested: false };

    /// Stops between two items: what was already moved stays in the Recycle Bin.
    public void CancelClean()
    {
        if (!CanCancelClean) return;
        _cleanCts!.Cancel();
        CleaningLabel = Loc.T("Arrêt après l’élément en cours…", "Stopping after the current item…");
    }

    /// Every cancellable operation starts and ends here, so the Stop button always matches what runs.
    internal CancellationTokenSource BeginCleaning(string label = "")
    {
        var cancel = _cleanCts = new CancellationTokenSource();
        CleaningLabel = label;
        IsCleaning = true;
        NotifyScope();
        return cancel;
    }

    internal void EndCleaning()
    {
        _cleanCts = null;
        IsCleaning = false;
        CleaningLabel = "";
        NotifyScope();
    }

    internal async Task<CleanOutcome?> CleanDeletedAppAsync(string appName, IReadOnlyList<string> paths)
    {
        var result = await RunCleanAsync([], paths.Select(p => (appName, p)).ToList(), "deleted-app");
        if (result?.MovedCount > 0) await ScanUninstallerAsync();
        return result;
    }

    public Task<CleanOutcome?> CleanSelectedAsync() => RunCleanAsync(CacheItems.Where(i => i.IsSelected).ToList(), [], "manual");

    public Task<CleanOutcome?> CleanSafeItemsAsync() => RunCleanAsync(CacheItems.Where(i => i.IsSafe).ToList(),
        DevItems.Where(i => i.IsSafe && i.Section == DevSectionKind.GlobalCache)
            .SelectMany(i => i.Paths.Select(path => (i.Title, path))).ToList(), "safe");

    public Task<CleanOutcome?> CleanSelectedDevAsync()
    {
        var selected = DevItems.Where(i => i.IsSelected && i.CanSelect).ToList();
        var reviewed = selected.SelectMany(i => i.Paths.Select(path => (path, item: i)))
            .DistinctBy(p => p.path, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(p => p.path, p => p.item, StringComparer.OrdinalIgnoreCase);
        return RunCleanAsync([], selected.SelectMany(i => i.Paths.Select(path => (i.Title, path))).ToList(),
            "manual", devTargets: reviewed);
    }

    public Task<CleanOutcome?> CleanSelectedLargeFilesAsync()
    {
        var selected = LargeFileItems.Where(i => i.IsSelected && i.CanSelect).ToList();
        var duplicateKeepers = DuplicateFileVerifier.ResolveKeepers(
            LargeFileItems.Select(i => (i.FullPath, i.DuplicateGroupId, i.IsSelected)));
        var models = selected.Select(i => i.Ollama).OfType<OllamaModel>().ToArray();
        return RunCleanAsync([], selected.Select(i => (i.Name, i.FullPath)).ToList(), "manual", duplicateKeepers, models: models,
            scanned: Stamps(selected.Select(i => (i.FullPath, i.Bytes, i.LastModified))));
    }

    public Task<CleanOutcome?> CleanSelectedUninstallAsync()
    {
        var targets = new List<(string, string)>();
        // Installed apps require the separate per-folder review dialog.
        if (UninstallSubTab == UninstallerSubTab.InstalledApps) return Task.FromResult<CleanOutcome?>(null);
        if (UninstallSubTab == UninstallerSubTab.Leftovers)
            targets.AddRange(OrphanLeftovers.Where(i => i.IsSelected).Select(i => (i.FolderName, i.FullPath)));
        else targets.AddRange(CliTools.Where(i => i.IsSelected).Select(i => (i.Name, i.Path)));
        return RunCleanAsync([], targets, "manual");
    }

    internal static Dictionary<string, ScanStamp> Stamps(IEnumerable<(string Path, long Bytes, DateTime Modified)> items) =>
        items.DistinctBy(i => i.Path, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(i => i.Path, i => new ScanStamp(i.Bytes, i.Modified), StringComparer.OrdinalIgnoreCase);

    private async Task<CleanOutcome?> RunCleanAsync(List<CacheItem> caches, List<(string Title, string Path)> paths,
        string trigger, IReadOnlyDictionary<string, string>? duplicateKeepers = null,
        IReadOnlyDictionary<string, DevItem>? devTargets = null, OllamaModel[]? models = null,
        IReadOnlyDictionary<string, ScanStamp>? scanned = null)
    {
        if (!CanClean || caches.Count + paths.Count == 0) return null;
        EnsureScanContext();
        var scope = CreateScope();
        var context = _scopeSession.Current;
        var selectedLargePaths = LargeFileItems.Where(i => i.IsSelected)
            .Select(i => i.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        using var cancel = BeginCleaning();
        var token = cancel.Token;
        var progress = new Progress<string>(name =>
        {
            if (CanCancelClean) CleaningLabel = Loc.T($"Nettoyage de {name}…", $"Cleaning {name}…");
        });
        CleanOutcome outcome;
        try
        {
            var cached = caches.Count == 0 ? new CleanOutcome(0, 0, [], []) : await FileDeleter.CleanAsync(caches, progress, scope, token: token);
            var ordinary = paths.Where(p => models == null || !models.Any(m => m.Manifest == p.Path)).ToList();
            var direct = ordinary.Count == 0 ? new CleanOutcome(0, 0, [], [])
                : await FileDeleter.CleanPathsAsync(ordinary, progress, scope, duplicateKeepers, devTargets, token, scanned);
            outcome = new(cached.FreedBytes + direct.FreedBytes, cached.MovedCount + direct.MovedCount,
                cached.MovedPaths.Concat(direct.MovedPaths).ToList(), cached.Failures.Concat(direct.Failures).ToList());
            if (models is { Length: > 0 } && _scopeSession.IsCurrent(context) && !token.IsCancellationRequested)
            {
                var cleaned = await Task.Run(() => FileDeleter.CleanOllama(models, scope, progress));
                outcome = new(outcome.FreedBytes + cleaned.FreedBytes, outcome.MovedCount + cleaned.MovedCount,
                    outcome.MovedPaths.Concat(cleaned.MovedPaths).ToList(), outcome.Failures.Concat(cleaned.Failures).ToList());
            }
            if (trigger != "deleted-app" && Settings.EmptyRecycleBinAfterCleaning && outcome.MovedCount > 0 && !token.IsCancellationRequested)
            {
                outcome = outcome with { RecycleBinEmptyRequested = true };
                CleaningLabel = Loc.T("Vidage automatique de la Corbeille…", "Emptying Recycle Bin automatically…");
                var emptied = await RecycleBin.EmptyAsync(scope.Roots);
                if (emptied.Failures.Count > 0)
                {
                    SetTrashActionMessage("Le nettoyage est terminé, mais la Corbeille n'a pas pu être entièrement vidée.",
                        "Cleaning finished, but the Recycle Bin could not be emptied completely.");
                    outcome = outcome with { Failures = outcome.Failures.Concat(emptied.Failures.Select(f => new CleanFailure(Loc.T("Corbeille", "Recycle Bin"), f))).ToList() };
                }
                else outcome = outcome with { RecycleBinEmptied = true };
                RefreshDisk();
            }
            RecordOutcome(outcome, trigger);
            if (!_scopeSession.IsCurrent(context)) return outcome;
            _scopeCache.Clear();
            ClearSelections();
            // Keep failed large-file selections available for an explicit retry.
            var movedPaths = outcome.MovedPaths.ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var item in LargeFileItems.Where(i => selectedLargePaths.Contains(i.FullPath)
                && !movedPaths.Contains(i.FullPath) && (File.Exists(i.FullPath) || Directory.Exists(i.FullPath))))
                item.IsSelected = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // An unexpected error must end as a reported failure, not as the
            // fatal "reinstall Purge" screen. The history and a rescan show what moved.
            App.LogCrash("Clean " + trigger, ex);
            outcome = new(0, 0, [], [new CleanFailure(Loc.T("Nettoyage", "Cleaning"), ex.Message)]);
            RecordOutcome(outcome, trigger);
            _scopeCache.Clear();
        }
        finally { EndCleaning(); }
        if (_scopeSession.IsCurrent(context))
        {
            if (caches.Count > 0) await ScanAppCachesAsync();
            if (models is { Length: > 0 } && _scopeSession.IsCurrent(context)) await ScanLargeFilesAsync();
            if (paths.Count > 0)
            {
                if (DevItems.Any(d => d.Paths.Any(dp => paths.Any(p => string.Equals(p.Path, dp, StringComparison.OrdinalIgnoreCase)))))
                    await ScanDevToolsAsync();

                if (!_scopeSession.IsCurrent(context)) return outcome;
                // An attempted move is not a successful one. Failed files must
                // remain in the current view until a later scan or retry.
                var removed = outcome.MovedPaths.ToHashSet(StringComparer.OrdinalIgnoreCase);
                OnUi(() =>
                {
                    var remaining = LargeFileItems
                        .Where(l => !removed.Contains(l.FullPath) && (File.Exists(l.FullPath) || Directory.Exists(l.FullPath)))
                        .ToList();
                    DuplicateAndAiScanner.NormalizeDuplicateGroups(remaining);
                    if (remaining.Count != LargeFileItems.Count)
                        Replace(LargeFileItems, remaining);
                    var remainingOneDrive = OneDriveItems
                        .Where(o => !removed.Contains(o.FullPath) && File.Exists(o.FullPath))
                        .ToList();
                    if (remainingOneDrive.Count != OneDriveItems.Count)
                        Replace(OneDriveItems, remainingOneDrive);
                    RefreshAllFilteredViews();
                    NotifyTotals();
                });
            }
            RefreshDisk();
            SaveScopeSnapshot();
            SaveScanCache();
        }
        return outcome;
    }

    public bool LaunchAppUninstaller(InstalledAppItem app)
    {
        var command = string.IsNullOrWhiteSpace(app.UninstallString) ? app.QuietUninstallString : app.UninstallString;
        if (!app.CanUninstall || !CanClean || string.IsNullOrWhiteSpace(command)) return false;
        try
        {
            // The registered uninstaller owns removal of files, services and
            // registry keys. Never trash an installed application's directory.
            Process.Start(UninstallCommand.CreateStartInfo(command))?.Dispose();
            return true;
        }
        catch (Exception ex) { App.LogCrash("Launch uninstaller", ex); return false; }
    }

    public string LastCleanTrigger { get; private set; } = "";

    public void RecordOutcome(CleanOutcome outcome, string trigger)
    {
        AppData.AppendHistory(History, new() { Date = DateTime.Now, Trigger = trigger, FreedBytes = outcome.FreedBytes,
            RecycleBinEmptied = outcome.RecycleBinEmptied,
            RecycleBinEmptyRequested = outcome.RecycleBinEmptyRequested,
            ItemCount = outcome.MovedCount, Moved = outcome.MovedPaths.ToList(),
            Skipped = outcome.Failures.Select(f => $"{f.Path}: {f.Reason}").ToList() });
        LastCleanTrigger = trigger;
        LastCleanOutcome = outcome;
        if (outcome.FreedBytes > 0 || outcome.MovedCount > 0 || outcome.Failures.Count > 0) ShowCelebration = true;
        RefreshDisk();
    }

    public void DismissCelebration() => ShowCelebration = false;
}
