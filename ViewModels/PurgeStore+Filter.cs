using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using PurgeWin.Models;
using PurgeWin.Utilities;

namespace PurgeWin.ViewModels;

public enum SafetyFilter { All, Safe, CheckFirst }
public enum SortOrder { Largest, Name, DateModified }
public enum DevSectionFilter { All, GlobalCache, AndroidAvd, ProjectArtifact, OrphanWorktree, ToolVersion }

public sealed partial class PurgeStore
{
    [ObservableProperty] public partial SafetyFilter CurrentFilter { get; set; } = SafetyFilter.All;
    [ObservableProperty] public partial SortOrder CurrentSort { get; set; } = SortOrder.Largest;
    [ObservableProperty] public partial bool? IsAllSelected { get; set; } = false;

    [ObservableProperty] public partial DevSectionFilter DevFilter { get; set; } = DevSectionFilter.All;
    [ObservableProperty] public partial SortOrder DevSort { get; set; } = SortOrder.Largest;

    [ObservableProperty] public partial LargeFileCategory LargeCategory { get; set; } = LargeFileCategory.All;
    [ObservableProperty] public partial long LargeMinBytes { get; set; } = LargeFileScannerThreshold;
    [ObservableProperty] public partial int LargeMinAgeDays { get; set; } = 0;
    [ObservableProperty] public partial string LargeSearchQuery { get; set; } = "";

    [ObservableProperty] public partial UninstallerSubTab UninstallSubTab { get; set; } = UninstallerSubTab.InstalledApps;
    [ObservableProperty] public partial string UninstallSearchQuery { get; set; } = "";
    [ObservableProperty] public partial AppSortOption UninstallSortOption { get; set; } = AppSortOption.Largest;
    [ObservableProperty] public partial bool IsUninstallGridView { get; set; } = true;

    private const long LargeFileScannerThreshold = 5L * 1024 * 1024;

    public ObservableCollection<CacheItem> FilteredCacheItems { get; } = new BulkObservableCollection<CacheItem>();
    public ObservableCollection<DevItem> FilteredDevItems { get; } = new BulkObservableCollection<DevItem>();
    public ObservableCollection<LargeFileItem> FilteredLargeFiles { get; } = new BulkObservableCollection<LargeFileItem>();
    public ObservableCollection<InstalledAppItem> FilteredInstalledApps { get; } = new BulkObservableCollection<InstalledAppItem>();
    public ObservableCollection<OrphanLeftoverItem> FilteredOrphanLeftovers { get; } = new BulkObservableCollection<OrphanLeftoverItem>();
    public ObservableCollection<CliToolItem> FilteredCliTools { get; } = new BulkObservableCollection<CliToolItem>();

    public int AllCount => CacheItems.Count;
    public int CheckFirstCount => CacheItems.Count(i => !i.IsSafe);
    public int SelectedCount => CacheItems.Count(i => i.IsSelected);
    public long SelectedBytes => CacheItems.Where(i => i.IsSelected).Sum(i => i.Bytes);

    public int SelectedDevCount => DevItems.Count(i => i.IsSelected);
    public long SelectedDevBytes => DevItems.Where(i => i.IsSelected).Sum(i => i.Bytes);

    public int SelectedLargeCount => LargeFileItems.Count(i => i.IsSelected);
    public long SelectedLargeBytes => LargeFileItems.Where(i => i.IsSelected).Sum(i => i.Bytes);

    public int SelectedUninstallCount => UninstallSubTab switch
    {
        UninstallerSubTab.InstalledApps => InstalledApps.Count(i => i.IsSelected),
        UninstallerSubTab.Leftovers => OrphanLeftovers.Count(i => i.IsSelected),
        _ => CliTools.Count(i => i.IsSelected),
    };

    public long SelectedUninstallBytes => UninstallSubTab switch
    {
        UninstallerSubTab.InstalledApps => InstalledApps.Where(i => i.IsSelected)
            .Sum(i => i.TotalBytes),
        UninstallerSubTab.Leftovers => OrphanLeftovers.Where(i => i.IsSelected).Sum(i => i.Bytes),
        _ => CliTools.Where(i => i.IsSelected).Sum(i => i.Bytes),
    };

    public string CacheSubtitle => CacheItems.Count == 0
        ? EmptyScanText(CachePhase)
        : Loc.T($"{CacheItems.Count} élément{(CacheItems.Count == 1 ? "" : "s")} · {ByteFormatter.Format(CacheBytes)} récupérables",
                $"{CacheItems.Count} item{(CacheItems.Count == 1 ? "" : "s")} · {ByteFormatter.Format(CacheBytes)} reclaimable");

    public string DevSubtitle => DevItems.Count == 0
        ? EmptyScanText(DevPhase)
        : Loc.T($"{DevItems.Count} élément{(DevItems.Count == 1 ? "" : "s")} · {ByteFormatter.Format(DevBytes)} récupérables",
                $"{DevItems.Count} item{(DevItems.Count == 1 ? "" : "s")} · {ByteFormatter.Format(DevBytes)} reclaimable");

    public string LargeSubtitle => LargeFileItems.Count == 0
        ? EmptyScanText(LargePhase)
        : Loc.T($"{LargeFileItems.Count} fichier{(LargeFileItems.Count == 1 ? "" : "s")} · {ByteFormatter.Format(LargeFileBytes)} au total",
                $"{LargeFileItems.Count} file{(LargeFileItems.Count == 1 ? "" : "s")} · {ByteFormatter.Format(LargeFileBytes)} total");

    public string UninstallSubtitle => (InstalledApps.Count + OrphanLeftovers.Count + CliTools.Count) == 0
        ? EmptyScanText(UninstallPhase)
        : Loc.T($"{InstalledApps.Count} application{Plural(InstalledApps.Count)} · {OrphanLeftovers.Count} reste{Plural(OrphanLeftovers.Count)} · {CliTools.Count} outil{Plural(CliTools.Count)} CLI",
                $"{InstalledApps.Count} app{Plural(InstalledApps.Count)} · {OrphanLeftovers.Count} leftover{Plural(OrphanLeftovers.Count)} · {CliTools.Count} CLI tool{Plural(CliTools.Count)}");

    private static string Plural(int count) => count == 1 || (!Loc.IsEn && count == 0) ? "" : "s";

    private static string EmptyScanText(ScanPhase phase) => phase switch
    {
        ScanPhase.Scanning => Loc.T("Analyse de ce périmètre en cours…", "Scanning this scope…"),
        ScanPhase.Done => Loc.T("Aucun élément détecté sur ce périmètre", "No items found in this scope"),
        ScanPhase.Failed => Loc.T("Analyse incomplète — actualisez pour réessayer", "Incomplete scan — refresh to retry"),
        _ => Loc.T("Pas encore analysé sur ce périmètre", "This scope has not been scanned yet")
    };

    public string SelectedSummaryText => FormatSelected(SelectedCount, SelectedBytes);
    public string SelectedDevSummaryText => FormatSelected(SelectedDevCount, SelectedDevBytes);
    public string SelectedLargeSummaryText => FormatSelected(SelectedLargeCount, SelectedLargeBytes);
    public string SelectedUninstallSummaryText => FormatSelected(SelectedUninstallCount, SelectedUninstallBytes);

    private static string FormatSelected(int count, long bytes) => count == 0
        ? Loc.T("Aucun élément sélectionné", "No items selected")
        : Loc.T($"{count} sélectionné{(count > 1 ? "s" : "")} ({ByteFormatter.Format(bytes)})",
                $"{count} selected ({ByteFormatter.Format(bytes)})");

    public void SetFilter(SafetyFilter filter) { CurrentFilter = filter; ApplyFilter(); }
    public void SetSort(SortOrder sort) { CurrentSort = sort; ApplyFilter(); }

    public void ApplyFilter()
    {
        var items = CacheItems.AsEnumerable();
        items = CurrentFilter switch
        {
            SafetyFilter.Safe => items.Where(i => i.IsSafe),
            SafetyFilter.CheckFirst => items.Where(i => !i.IsSafe),
            _ => items
        };
        items = CurrentSort switch
        {
            SortOrder.Name => items.OrderBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase),
            SortOrder.DateModified => items.OrderByDescending(i => i.LastModified),
            _ => items.OrderByDescending(i => i.Bytes)
        };
        Replace(FilteredCacheItems, items);
        UpdateSelectAllState();
        NotifySelection();
    }

    public SafetyFilter DevSafety { get; set; }

    public IEnumerable<DevItem> DevSectionItems()
    {
        var items = DevItems.AsEnumerable();
        items = DevFilter switch
        {
            DevSectionFilter.GlobalCache => items.Where(i => i.Section == DevSectionKind.GlobalCache),
            DevSectionFilter.AndroidAvd => items.Where(i => i.Section == DevSectionKind.AndroidAvd),
            DevSectionFilter.ProjectArtifact => items.Where(i => i.Section == DevSectionKind.ProjectArtifact),
            DevSectionFilter.ToolVersion => items.Where(i => i.Section == DevSectionKind.ToolVersion),
            DevSectionFilter.OrphanWorktree => items.Where(i => i.Section == DevSectionKind.OrphanWorktree),
            _ => items
        };
        return items;
    }

    public void ApplyDevFilter()
    {
        var items = DevSectionItems().Where(i => DevSafety == SafetyFilter.All ||
            (DevSafety == SafetyFilter.Safe ? i.IsSafe : !i.IsSafe));
        items = DevSort switch
        {
            SortOrder.Name => items.OrderBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase),
            SortOrder.DateModified => items.OrderByDescending(i => i.LastModified),
            _ => items.OrderByDescending(i => i.Bytes)
        };
        Replace(FilteredDevItems, items);
        NotifyDevSelection();
    }

    public void ApplyLargeFilter()
    {
        var query = LargeSearchQuery.Trim();
        var cutoff = LargeMinAgeDays > 0 ? DateTime.Now.AddDays(-LargeMinAgeDays) : DateTime.MaxValue;
        var matches = LargeFileItems.Where(i => i.Bytes >= LargeMinBytes && i.LastModified <= cutoff
            && MatchesLargeSearch(i, query)).ToList();
        UpdateLargeCounts(matches);
        foreach (var item in FilteredLargeFiles) item.GroupHeading = null;
        var visible = LargeCategory switch
        {
            LargeFileCategory.All => matches,
            LargeFileCategory.Duplicate => matches.Where(i => i.IsDuplicate),
            LargeFileCategory.OneDrive => matches.Where(i => i.IsOneDriveSynced),
            _ => matches.Where(i => i.Category == LargeCategory)
        };
        Replace(FilteredLargeFiles, LargeCategory == LargeFileCategory.Duplicate
            ? OrderDuplicateGroups(visible) : OrderLarge(visible, i => i.Bytes, i => i.LastModified, i => i.Name));
        NotifyLargeSelection();
    }

    public void KeepOneOfEachDuplicate()
    {
        if (IsScanning || IsCleaning) return;
        var visible = FilteredLargeFiles.ToHashSet();
        UpdateLargeSelection(LargeFileItems, item => visible.Contains(item) && item.IsDuplicate && item.CanSelect);
    }

    public void ApplyUninstallFilter()
    {
        var q = UninstallSearchQuery.Trim();
        var apps = InstalledApps.Where(a => string.IsNullOrEmpty(q) || a.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase));
        apps = UninstallSortOption switch
        {
            AppSortOption.Smallest => apps.OrderBy(a => a.TotalBytes),
            AppSortOption.NameAZ => apps.OrderBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase),
            _ => apps.OrderByDescending(a => a.TotalBytes)
        };
        Replace(FilteredInstalledApps, apps);

        Replace(FilteredOrphanLeftovers, OrphanLeftovers.Where(o => string.IsNullOrEmpty(q) || o.FolderName.Contains(q, StringComparison.OrdinalIgnoreCase)));

        Replace(FilteredCliTools, CliTools.Where(c => string.IsNullOrEmpty(q) || c.Name.Contains(q, StringComparison.OrdinalIgnoreCase)));

        NotifyUninstallSelection();
    }

    public void SelectAll(bool select)
    {
        foreach (var item in FilteredCacheItems) item.IsSelected = select;
        UpdateSelectAllState();
        NotifySelection();
    }

    public void SelectAllDev(bool select)
    {
        foreach (var item in FilteredDevItems) item.IsSelected = select && item.CanSelect && item.IsSafe;
        NotifyDevSelection();
    }

    public void NotifySelection()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(SelectedBytes));
        OnPropertyChanged(nameof(SelectedSummaryText));
        UpdateSelectAllState();
    }

    public void NotifyDevSelection()
    {
        OnPropertyChanged(nameof(SelectedDevCount));
        OnPropertyChanged(nameof(SelectedDevBytes));
        OnPropertyChanged(nameof(SelectedDevSummaryText));
    }

    public void NotifyLargeSelection()
    {
        OnPropertyChanged(nameof(SelectedLargeCount));
        OnPropertyChanged(nameof(SelectedLargeBytes));
        OnPropertyChanged(nameof(SelectedLargeSummaryText));
    }

    public void NotifyUninstallSelection()
    {
        OnPropertyChanged(nameof(SelectedUninstallCount));
        OnPropertyChanged(nameof(SelectedUninstallBytes));
        OnPropertyChanged(nameof(SelectedUninstallSummaryText));
        OnPropertyChanged(nameof(IsAllUninstallSelected));
    }

    private void NotifyTotals()
    {
        OnPropertyChanged(nameof(CacheBytes));
        OnPropertyChanged(nameof(DevBytes));
        OnPropertyChanged(nameof(LargeFileBytes));
        OnPropertyChanged(nameof(InstalledAppBytes));
        OnPropertyChanged(nameof(LeftoverBytes));
        OnPropertyChanged(nameof(TotalReclaimableBytes));
        OnPropertyChanged(nameof(SafeBytes));
        OnPropertyChanged(nameof(SafeCount));
        OnPropertyChanged(nameof(AllCount));
        OnPropertyChanged(nameof(CheckFirstCount));
        OnPropertyChanged(nameof(CacheSubtitle));
        OnPropertyChanged(nameof(DevSubtitle));
        OnPropertyChanged(nameof(LargeSubtitle));
        OnPropertyChanged(nameof(UninstallSubtitle));
        NotifySelection();
        NotifyDevSelection();
        NotifyLargeSelection();
        NotifyOneDriveSelection();
        NotifyUninstallSelection();
    }

    private void UpdateSelectAllState()
    {
        if (FilteredCacheItems.Count == 0) IsAllSelected = false;
        else
        {
            var sel = FilteredCacheItems.Count(i => i.IsSelected);
            IsAllSelected = sel == FilteredCacheItems.Count ? true : sel == 0 ? false : null;
        }
    }
}
