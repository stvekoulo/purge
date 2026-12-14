using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Dispatching;
using PurgeWin.Models;
using PurgeWin.Services;
using PurgeWin.Utilities;

namespace PurgeWin.ViewModels;

public enum AppTab { Overview, AppCaches, DevTools, LargeFiles, OneDrive, Uninstaller, Optimization, Settings, About }
public enum OverviewSubPage { Summary, EverythingElse }
public enum ScanPhase { NotScanned, Scanning, Done, Failed }

public sealed partial class PurgeStore : ObservableObject
{
    public static PurgeStore Shared { get; } = new();
    private DispatcherQueue? _ui;
    private readonly ScopeSession _scopeSession = new();
    public AppSettings Settings { get; }
    public HistoryLog History { get; }
    public ObservableCollection<DriveVolumeItem> Drives { get; } = new BulkObservableCollection<DriveVolumeItem>();
    public ObservableCollection<CacheItem> CacheItems { get; } = new BulkObservableCollection<CacheItem>();
    public ObservableCollection<DevItem> DevItems { get; } = new BulkObservableCollection<DevItem>();
    public ObservableCollection<LargeFileItem> LargeFileItems { get; } = new BulkObservableCollection<LargeFileItem>();
    public ObservableCollection<InstalledAppItem> InstalledApps { get; } = new BulkObservableCollection<InstalledAppItem>();
    public ObservableCollection<OrphanLeftoverItem> OrphanLeftovers { get; } = new BulkObservableCollection<OrphanLeftoverItem>();
    public ObservableCollection<CliToolItem> CliTools { get; } = new BulkObservableCollection<CliToolItem>();
    public ObservableCollection<EverythingElseFolder> EverythingElseFolders { get; } = new BulkObservableCollection<EverythingElseFolder>();

    [ObservableProperty] public partial AppTab SelectedTab { get; set; } = AppTab.Overview;
    [ObservableProperty] public partial OverviewSubPage OverviewPage { get; set; }
    [ObservableProperty] public partial ScanPhase CachePhase { get; set; }
    [ObservableProperty] public partial ScanPhase DevPhase { get; set; }
    [ObservableProperty] public partial ScanPhase LargePhase { get; set; }
    [ObservableProperty] public partial ScanPhase UninstallPhase { get; set; }
    [ObservableProperty] public partial ScanPhase EverythingElsePhase { get; set; }
    [ObservableProperty] public partial DateTime? LastScan { get; set; }
    [ObservableProperty] public partial long DiskTotal { get; set; }
    [ObservableProperty] public partial long DiskFree { get; set; }
    [ObservableProperty] public partial long TrashBytes { get; set; }
    [ObservableProperty] public partial long TrashItemCount { get; set; }
    [ObservableProperty] public partial bool IsCleaning { get; set; }
    [ObservableProperty] public partial string CleaningLabel { get; set; } = "";
    [ObservableProperty] public partial string ScanLabel { get; set; } = "";
    private enum ScanNotice { None, Stopped, Incomplete }
    private ScanNotice _scanNotice;
    public string ScanError => _scanNotice switch
    {
        ScanNotice.Stopped => Loc.T("Analyse arrêtée. Actualisez pour continuer.", "Scan stopped. Refresh to continue."),
        ScanNotice.Incomplete => Loc.T("Analyse incomplète. Actualisez pour réessayer.", "Incomplete scan. Refresh to try again."),
        _ => "",
    };

    private void SetScanNotice(ScanNotice notice)
    {
        _scanNotice = notice;
        OnPropertyChanged(nameof(ScanError));
    }

    private PurgeStore()
    {
        Settings = AppData.Load<AppSettings>("settings.json");
        History = AppData.Load<HistoryLog>("history.json");
        Settings.ExcludedPaths ??= [];
        Settings.CustomProjectRoots ??= [];
        Settings.SelectedDrive = string.IsNullOrWhiteSpace(Settings.SelectedDrive)
            || Settings.SelectedDrive.Equals(DriveVolumeItem.AllDrivesKey, StringComparison.OrdinalIgnoreCase)
            ? DriveVolumeItem.AllDrivesKey
            : (PathScope.Normalize(Settings.SelectedDrive) is { } selected ? (Path.GetPathRoot(selected) ?? DriveVolumeItem.AllDrivesKey) : DriveVolumeItem.AllDrivesKey);
        History.Entries ??= [];
        Loc.SetLanguage(Settings.Language);
        RefreshDisk();
        _scopeSession.Change(Settings.SelectedDrive, CreateScope());
        LoadScanCache();
    }

    private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _pendingUi = new();

    public void Attach(DispatcherQueue queue)
    {
        _ui = queue;
        while (_pendingUi.TryDequeue(out var action))
        {
            _ui.TryEnqueue(() => action());
        }
    }

    private void OnUi(Action action)
    {
        if (_ui != null)
        {
            if (_ui.HasThreadAccess) action();
            else _ui.TryEnqueue(() => action());
        }
        else
        {
            if (!Thread.CurrentThread.IsThreadPoolThread && !Thread.CurrentThread.IsBackground)
                action();
            else
                _pendingUi.Enqueue(action);
        }
    }

    public long DiskUsed => Math.Max(0, DiskTotal - DiskFree);
    public long CacheBytes => CacheItems.Sum(i => i.Bytes);
    public long DevBytes => DevItems.Where(i => i.CanSelect).Sum(i => i.Bytes);
    public long LargeFileBytes => LargeFileItems.Sum(i => i.Bytes);
    public long InstalledAppBytes => InstalledApps.Sum(i => i.AppBytes);
    public long LeftoverBytes => OrphanLeftovers.Sum(i => i.Bytes);
    public long TotalReclaimableBytes => CacheBytes + DevBytes + LargeFileBytes + LeftoverBytes;
    public long SafeBytes => CacheItems.Where(i => i.IsSafe).Sum(i => i.Bytes)
        + DevItems.Where(i => i.IsSafe && i.Section == DevSectionKind.GlobalCache).Sum(i => i.Bytes);
    public int SafeCount => CacheItems.Count(i => i.IsSafe)
        + DevItems.Count(i => i.IsSafe && i.Section == DevSectionKind.GlobalCache);
    private ScanPhase[] Phases => new[] { CachePhase, DevPhase, LargePhase, OneDrivePhase, UninstallPhase, OptimizationPhase, EverythingElsePhase };
    public bool IsScanning => Phases.Contains(ScanPhase.Scanning);
    private void UpdateScanNotice() => SetScanNotice(Phases.Contains(ScanPhase.Failed)
        ? ScanNotice.Incomplete : ScanNotice.None);
    public string LastScanText => IsScanning ? Loc.T("Analyse en cours…", "Scanning…")
        : LastScan == null ? Loc.T("Pas encore analysé", "Not scanned yet")
        : Loc.T("Analysé ", "Scanned ") + RelativeDate.Format(LastScan.Value);

    public bool IsCacheFresh(TimeSpan? maxAge = null)
    {
        var age = maxAge ?? TimeSpan.FromHours(24);
        return LastScan.HasValue && LastScan <= DateTime.Now && (DateTime.Now - LastScan.Value) < age && HasActiveDrives;
    }

    public async Task ScanEverythingAsync(bool force = true)
    {
        if (IsScanning || IsCleaning || !HasActiveDrives) return;
        bool refreshAll = force || !IsCacheFresh();
        EnsureScanContext();
        var context = _scopeSession.Current;
        (Func<ScanPhase> Phase, Func<Task> Scan)[] scans =
        [
            (() => CachePhase, ScanAppCachesAsync), (() => DevPhase, ScanDevToolsAsync),
            (() => LargePhase, ScanLargeFilesAsync), (() => OneDrivePhase, ScanOneDriveAsync),
            (() => UninstallPhase, ScanUninstallerAsync), (() => OptimizationPhase, ScanOptimizationAsync),
            (() => EverythingElsePhase, ScanEverythingElseAsync)
        ];
        foreach (var scan in scans)
        {
            if (!_scopeSession.IsCurrent(context)) return;
            if (refreshAll || scan.Phase() != ScanPhase.Done) await scan.Scan();
        }
    }

    private async Task RunScanAsync<T>(string label, Action<ScanPhase> phase,
        Func<ScanContext, Task<T>> scan, Action<T> apply)
    {
        if (IsScanning || IsCleaning || !HasActiveDrives) return;
        EnsureScanContext();
        var context = _scopeSession.Current;
        ScanLabel = label;
        phase(ScanPhase.Scanning);
        UpdateScanNotice();
        NotifyScanState();
        ScanPhase finalPhase = ScanPhase.NotScanned;
        try
        {
            var result = await scan(context);
            context.Token.ThrowIfCancellationRequested();
            OnUi(() => { if (_scopeSession.IsCurrent(context)) apply(result); });
            finalPhase = ScanPhase.Done;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            App.LogCrash($"Scan: {label}", ex);
            finalPhase = ScanPhase.Failed;
        }
        finally
        {
            OnUi(() =>
            {
                if (!_scopeSession.IsCurrent(context)) return;
                bool scanningLargeFiles = LargePhase == ScanPhase.Scanning;
                phase(finalPhase);
                ScanLabel = "";
                if (finalPhase == ScanPhase.Done)
                {
                    LastScan = DateTime.Now;
                    if (scanningLargeFiles)
                    {
                        _largeScan = LastScan;
                        SaveScanCache();
                    }
                }
                SaveScopeSnapshot();
                UpdateScanNotice();
                RefreshAllFilteredViews();
                NotifyTotals();
                NotifyScanState();
            });
        }
    }

    private Action<T> StreamLive<T>(ObservableCollection<T> collection, ScanContext context, Action<T>? attach = null)
    {
        long lastTick = 0;
        var buffer = new List<T>();
        return item =>
        {
            List<T>? batch = null;
            lock (buffer)
            {
                buffer.Add(item);
                long now = Environment.TickCount64;
                if (now - lastTick >= 220)
                {
                    lastTick = now;
                    batch = [..buffer];
                    buffer.Clear();
                }
            }
            if (batch is null) return;
            OnUi(() =>
            {
                if (!_scopeSession.IsCurrent(context)) return;
                foreach (var entry in batch)
                {
                    attach?.Invoke(entry);
                    collection.Add(entry);
                }
                RefreshAllFilteredViews();
                NotifyTotals();
            });
        };
    }

    // A streamed item can also occur in the final snapshot. Subscribe only once.
    private void AttachCacheItem(CacheItem item) => WatchSelection(item, CacheSelectionChanged);
    private void AttachDevItem(DevItem item) => WatchSelection(item, DevSelectionChanged);
    private void AttachLargeFileItem(LargeFileItem item) => WatchSelection(item, LargeSelectionChanged);

    private static void WatchSelection(ObservableObject item, System.ComponentModel.PropertyChangedEventHandler handler)
    {
        item.PropertyChanged -= handler;
        item.PropertyChanged += handler;
    }

    private void CacheSelectionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CacheItem.IsSelected)) NotifySelection();
    }

    private void DevSelectionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DevItem.IsSelected)) NotifyDevSelection();
    }

    private void LargeSelectionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (!_updatingLargeSelection && e.PropertyName == nameof(LargeFileItem.IsSelected)) NotifyLargeSelection();
    }

    public Task ScanAppCachesAsync() => RunScanAsync(Loc.T("Caches d'apps", "App caches"), p => CachePhase = p,
        c => { OnUi(() => CacheItems.Clear()); return CacheScanner.ScanAsync(StreamLive(CacheItems, c, AttachCacheItem), c.Scope.Excluded.ToHashSet(StringComparer.OrdinalIgnoreCase), c.Token, c.Scope.Roots); },
        items => Replace(CacheItems, items, AttachCacheItem));

    public Task ScanDevToolsAsync() => RunScanAsync(Loc.T("Outils de dev", "Dev tools"), p => DevPhase = p,
        c => { OnUi(() => DevItems.Clear()); return DevScanner.ScanAsync(StreamLive(DevItems, c, AttachDevItem), c.Scope.Excluded.ToHashSet(StringComparer.OrdinalIgnoreCase),
            Settings.StaleProjectDays, Settings.CustomProjectRoots.ToArray(), c.Scope.Roots, c.Token); },
        items => Replace(DevItems, items, AttachDevItem));

    public Task ScanLargeFilesAsync() => RunScanAsync(Loc.T("Fichiers volumineux", "Large files"), p => LargePhase = p,
        c => { OnUi(() => LargeFileItems.Clear()); return LargeFileScanner.ScanAsync(StreamLive(LargeFileItems, c, AttachLargeFileItem), c.Scope.Excluded.ToHashSet(StringComparer.OrdinalIgnoreCase), c.Scope.Roots, c.Token, Settings.CustomLargeFileRoots?.ToArray()); },
        items => Replace(LargeFileItems, items, AttachLargeFileItem));

    public Task ScanUninstallerAsync() => RunScanAsync(Loc.T("Applications et restes", "Apps and leftovers"), p => UninstallPhase = p,
        c => UninstallScanner.ScanAllAsync(c.Scope.Excluded.ToHashSet(StringComparer.OrdinalIgnoreCase), c.Token, c.Scope.Roots,
            c.Key == DriveVolumeItem.AllDrivesKey),
        result =>
        {
            Replace(InstalledApps, result.Apps, item => item.PropertyChanged += (_, _) => NotifyUninstallSelection());
            Replace(OrphanLeftovers, result.Orphans, item => item.PropertyChanged += (_, _) => NotifyUninstallSelection());
            Replace(CliTools, result.CliTools, item => item.PropertyChanged += (_, _) => NotifyUninstallSelection());
        });

    public Task ScanEverythingElseAsync() => RunScanAsync(Loc.T("Carte des dossiers", "Folder map"), p => EverythingElsePhase = p,
        c => EverythingElseScanner.MeasureAsync(DiskUsed, 0, TrashBytes, c.Scope.Roots, c.Token, c.Scope.Excluded),
        items => Replace(EverythingElseFolders, items));

    private static void Replace<T>(ObservableCollection<T> collection, IEnumerable<T> items, Action<T>? attach = null)
    {
        var snapshot = items.ToArray();
        foreach (var item in snapshot) attach?.Invoke(item);
        if (collection is BulkObservableCollection<T> bulk) bulk.ReplaceAll(snapshot);
        else { collection.Clear(); foreach (var item in snapshot) collection.Add(item); }
    }

    private void NotifyScanState()
    {
        OnPropertyChanged(nameof(IsScanning));
        OnPropertyChanged(nameof(LastScanText));
        OnPropertyChanged(nameof(ScopeStatus));
    }
}
