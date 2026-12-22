using System.Diagnostics;
using PurgeWin.Models;
using PurgeWin.Services;
using PurgeWin.Utilities;

namespace PurgeWin.ViewModels;

public sealed partial class PurgeStore
{
    public bool? IsAllUninstallSelected
    {
        get
        {
            var (total, selected) = UninstallSubTab switch
            {
                UninstallerSubTab.InstalledApps => (FilteredInstalledApps.Count(a => a.CanUninstall), FilteredInstalledApps.Count(a => a.CanUninstall && a.IsSelected)),
                UninstallerSubTab.Leftovers => (FilteredOrphanLeftovers.Count, FilteredOrphanLeftovers.Count(o => o.IsSelected)),
                _ => (FilteredCliTools.Count, FilteredCliTools.Count(c => c.IsSelected)),
            };
            if (total == 0 || selected == 0) return false;
            return selected == total ? true : null;
        }
    }

    public void SelectAllUninstall(bool select)
    {
        switch (UninstallSubTab)
        {
            case UninstallerSubTab.InstalledApps:
                foreach (var app in FilteredInstalledApps) app.IsSelected = select && app.CanUninstall;
                break;
            case UninstallerSubTab.Leftovers:
                foreach (var orphan in FilteredOrphanLeftovers) orphan.IsSelected = select;
                break;
            default:
                foreach (var cli in FilteredCliTools) cli.IsSelected = select;
                break;
        }
        NotifyUninstallSelection();
        OnPropertyChanged(nameof(IsAllUninstallSelected));
    }

    internal bool CanReviewLeftover(InstalledAppItem owner, AppLeftoverItem item)
    {
        if (!owner.CanUninstall || !item.IsExactMatch || !owner.Leftovers.Contains(item)
            || !CurrentScanContext.Scope.CanDelete(item.Path) || DeletionSafetyPolicy.IsProtected(item.Path)
            || DeletionSafetyPolicy.IsSystemPath(item.Path)) return false;
        // A shared parent must stay even when both apps were initially ticked.
        return !InstalledApps.Where(a => a != owner)
            .SelectMany(a => a.Leftovers.Select(l => l.Path).Append(a.InstallLocation))
            .Any(p => !string.IsNullOrWhiteSpace(p) && (PathScope.IsWithin(p, item.Path) || PathScope.IsWithin(item.Path, p)));
    }

    public async Task<CleanOutcome?> UninstallAppsAndCleanAsync(
        IReadOnlyList<InstalledAppItem> apps, IReadOnlySet<string> approvedPaths, bool preferUnattended = false)
    {
        if (!CanClean || apps.Count == 0) return null;
        EnsureScanContext();
        var scope = CreateScope();
        var context = _scopeSession.Current;
        var reviewed = apps.ToDictionary(a => a, a => a.Leftovers
            .Where(l => approvedPaths.Contains(l.Path) && CanReviewLeftover(a, l)).ToList());

        using var cancel = BeginCleaning();

        long freedAppBytes = 0;
        int uninstalledApps = 0;
        var movedPaths = new List<string>();
        var failures = new List<CleanFailure>();
        var leftoverTargets = new List<(string Title, string Path)>();
        CleanOutcome outcome;
        try
        {
            for (int i = 0; i < apps.Count; i++)
            {
                if (cancel.IsCancellationRequested || !_scopeSession.IsCurrent(context)) break;
                var app = apps[i];
                CleaningLabel = Loc.T(
                    $"Désinstallation de {app.DisplayName} ({i + 1}/{apps.Count})…",
                    $"Uninstalling {app.DisplayName} ({i + 1}/{apps.Count})…");

                bool appRemoved = false;
                // The registry's EstimatedSize is only a hint: count what actually left the disk.
                long InstalledBytes() => !string.IsNullOrEmpty(app.InstallLocation) && Directory.Exists(app.InstallLocation)
                    && !DeletionSafetyPolicy.IsProtected(app.InstallLocation) ? FolderSizing.Measure(app.InstallLocation).Bytes : 0;
                long before = 0;
                if (app.CanUninstall && (!string.IsNullOrWhiteSpace(app.UninstallString) || !string.IsNullOrWhiteSpace(app.QuietUninstallString)))
                {
                    before = await Task.Run(InstalledBytes);
                    appRemoved = await Task.Run(() => RunSingleUninstallAsync(app, preferUnattended, cancel.Token));
                }

                if (appRemoved)
                {
                    uninstalledApps++;
                    freedAppBytes += Math.Max(0, before - await Task.Run(InstalledBytes));
                    movedPaths.Add(app.DisplayName);

                    // Never infer permission to move an install directory or
                    // another product's cache from a similar display name.
                    if (_scopeSession.IsCurrent(context))
                        leftoverTargets.AddRange(reviewed[app].Where(l => CanReviewLeftover(app, l))
                            .Select(l => (app.DisplayName, l.Path)));
                }
                else
                {
                    failures.Add(new CleanFailure(app.DisplayName,
                        Loc.T("Désinstallation annulée ou non terminée", "Uninstallation cancelled or incomplete")));
                }
            }

            long cleanedBytes = 0;
            int cleanedCount = 0;
            if (leftoverTargets.Count > 0 && !cancel.IsCancellationRequested && _scopeSession.IsCurrent(context))
            {
                CleaningLabel = Loc.T(
                    "Nettoyage automatique des caches et données résiduelles…",
                    "Automatically cleaning caches and leftover data…");
                var progress = new Progress<string>(name =>
                {
                    if (CanCancelClean) CleaningLabel = Loc.T($"Nettoyage de {name}…", $"Cleaning {name}…");
                });

                var uniqueTargets = leftoverTargets
                    .GroupBy(t => t.Path, StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.First())
                    .Where(t => Directory.Exists(t.Path) || File.Exists(t.Path))
                    .ToList();

                var directOutcome = uniqueTargets.Count == 0
                    ? new CleanOutcome(0, 0, [], [])
                    : await FileDeleter.CleanPathsAsync(uniqueTargets, progress, scope, token: cancel.Token);

                cleanedBytes = directOutcome.FreedBytes;
                cleanedCount = directOutcome.MovedCount;
                movedPaths.AddRange(directOutcome.MovedPaths);
                failures.AddRange(directOutcome.Failures);
            }

            outcome = new CleanOutcome(
                freedAppBytes + cleanedBytes,
                uninstalledApps + cleanedCount,
                movedPaths,
                failures);

            if (Settings.EmptyRecycleBinAfterCleaning && cleanedCount > 0 && !cancel.IsCancellationRequested)
            {
                outcome = outcome with { RecycleBinEmptyRequested = true };
                CleaningLabel = Loc.T("Vidage automatique de la Corbeille…", "Emptying Recycle Bin automatically…");
                var emptied = await RecycleBin.EmptyAsync(scope.Roots);
                if (emptied.Failures.Count == 0)
                    outcome = outcome with { RecycleBinEmptied = true };
                else
                    outcome = outcome with { Failures = outcome.Failures.Concat(emptied.Failures
                        .Select(f => new CleanFailure(Loc.T("Corbeille", "Recycle Bin"), f))).ToList() };
            }

            RecordOutcome(outcome, "uninstall");
            _scopeCache.Clear();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            App.LogCrash("Uninstall apps", ex);
            failures.Add(new CleanFailure(Loc.T("Désinstallation", "Uninstall"), ex.Message));
            outcome = new CleanOutcome(freedAppBytes, uninstalledApps, movedPaths, failures);
            RecordOutcome(outcome, "uninstall");
            _scopeCache.Clear();
        }
        finally { EndCleaning(); }

        // RunScanAsync rejects scans while the cleaning lock is held.
        if (_scopeSession.IsCurrent(context))
        {
            await ScanUninstallerAsync();
            if (uninstalledApps > 0 && _scopeSession.IsCurrent(context)) await ScanAppCachesAsync();
            RefreshDisk();
        }
        return outcome;
    }

    private static async Task<bool> RunSingleUninstallAsync(InstalledAppItem app, bool preferUnattended, CancellationToken token)
    {
        if (!UninstallScanner.IsRegistryEntryPresent(app.Key)) return false;
        Process? proc = null;
        try
        {
            var psi = UninstallCommand.CreateUnattendedStartInfo(
                app.UninstallString, app.QuietUninstallString, preferUnattended);
            proc = Process.Start(psi);
        }
        catch
        {
            if (!string.IsNullOrWhiteSpace(app.UninstallString))
            {
                try { proc = Process.Start(UninstallCommand.CreateStartInfo(app.UninstallString)); }
                catch (Exception ex) { App.LogCrash("Fallback uninstaller start", ex); return false; }
            }
            else return false;
        }

        if (proc is null) return false;
        using var process = proc;
        var sw = Stopwatch.StartNew();
        bool EntryGone() => !UninstallScanner.IsRegistryEntryPresent(app.Key);

        // Purge stops waiting; the uninstaller itself is never killed halfway.
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        cts.CancelAfter(TimeSpan.FromMinutes(5));
        try { await proc.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException) { return EntryGone(); }
        catch (InvalidOperationException) { } // no process handle: the registry entry decides

        if (EntryGone()) return true;

        // Many Windows uninstallers (NSIS, Squirrel, Electron) spawn a child
        // process in %TEMP% and exit the initial process within 1-2 seconds.
        // Poll until the registry entry disappears or up to 60 seconds.
        int maxPolls = sw.Elapsed < TimeSpan.FromSeconds(4) ? 120 : 20;
        for (int p = 0; p < maxPolls && !token.IsCancellationRequested; p++)
        {
            await Task.Delay(500);
            if (EntryGone()) return true;
        }

        return EntryGone();
    }
}
