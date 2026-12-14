using PurgeWin.Models;
using PurgeWin.Services;
using PurgeWin.Utilities;

namespace PurgeWin.ViewModels;

public enum LargeSortOption { Largest, Smallest, Newest, Oldest, Name }

public sealed partial class PurgeStore
{
    private bool _updatingLargeSelection;
    public LargeSortOption LargeSort { get; set; }
    private readonly Dictionary<LargeFileCategory, int> _largeCounts = [];
    public int LargeCountFor(LargeFileCategory category) => _largeCounts.GetValueOrDefault(category);

    private static bool MatchesLargeSearch(LargeFileItem item, string query)
    {
        return query.Length == 0 || item.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.FullPath.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.FolderDisplay.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.SpecialLabel?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;
    }

    private void UpdateLargeCounts(List<LargeFileItem> matches)
    {
        _largeCounts.Clear();
        _largeCounts[LargeFileCategory.All] = matches.Count;
        foreach (var item in matches)
        {
            _largeCounts[item.Category] = LargeCountFor(item.Category) + 1;
            if (item.IsDuplicate && !item.IsDuplicateKeeper)
                _largeCounts[LargeFileCategory.Duplicate] = LargeCountFor(LargeFileCategory.Duplicate) + 1;
            if (item.IsOneDriveSynced)
                _largeCounts[LargeFileCategory.OneDrive] = LargeCountFor(LargeFileCategory.OneDrive) + 1;
        }
    }

    private IOrderedEnumerable<T> OrderLarge<T>(IEnumerable<T> source, Func<T, long> size,
        Func<T, DateTime> modified, Func<T, string> name) => LargeSort switch
    {
        LargeSortOption.Smallest => source.OrderBy(size),
        LargeSortOption.Newest => source.OrderByDescending(modified),
        LargeSortOption.Oldest => source.OrderBy(modified),
        LargeSortOption.Name => source.OrderBy(name, StringComparer.CurrentCultureIgnoreCase),
        _ => source.OrderByDescending(size),
    };

    private IEnumerable<LargeFileItem> OrderDuplicateGroups(IEnumerable<LargeFileItem> items)
    {
        var groups = items.GroupBy(i => i.DuplicateGroupId).Select(group => new
        {
            Members = group.OrderByDescending(i => i.IsDuplicateKeeper).ThenBy(i => i.FullPath, StringComparer.OrdinalIgnoreCase).ToArray(),
            Bytes = group.Where(i => !i.IsDuplicateKeeper).Sum(i => i.Bytes),
            Modified = group.Max(i => i.LastModified)
        });
        foreach (var group in OrderLarge(groups, g => g.Bytes, g => g.Modified, g => g.Members[0].Name))
        {
            var first = group.Members[0];
            var count = group.Members.Length;
            var total = first.DuplicateGroupCount;
            var size = ByteFormatter.Format(group.Bytes);
            first.GroupHeading = Loc.T($"{count}/{total} copies visibles · {size} en double", $"{count}/{total} copies shown · {size} in duplicates");
            foreach (var item in group.Members) yield return item;
        }
    }

    public void ChooseLargeKeeper(LargeFileItem keeper)
    {
        if (IsScanning || IsCleaning || !keeper.IsDuplicate || !FilteredLargeFiles.Contains(keeper)) return;
        var members = LargeFileItems.Where(i => i.DuplicateGroupId == keeper.DuplicateGroupId).ToList();
        // Changing the retained copy never adds a different file to the selection.
        keeper.IsSelected = false;
        foreach (var member in members) member.IsDuplicateKeeper = member == keeper;
        ApplyLargeFilter();
    }

    public void SelectVisibleLarge(bool select)
    {
        if (!IsScanning && !IsCleaning)
            UpdateLargeSelection(FilteredLargeFiles, item => select && item.CanSelect);
    }

    public void ClearLargeSelection()
    {
        if (!IsScanning && !IsCleaning) UpdateLargeSelection(LargeFileItems, _ => false);
    }

    private void UpdateLargeSelection(IEnumerable<LargeFileItem> files, Func<LargeFileItem, bool> select)
    {
        _updatingLargeSelection = true;
        try { foreach (var item in files) item.IsSelected = select(item); }
        finally { _updatingLargeSelection = false; NotifyLargeSelection(); }
    }

    public async Task ChangeLargeFoldersAsync(List<string> roots)
    {
        if (IsCleaning || IsScanning) return;
        Settings.CustomLargeFileRoots = roots;
        SaveSettings();
        _scopeCache.Clear();
        _largeScan = null;
        AppData.Save("scan-cache.json", new ScanCacheRecord());
        LargeFileItems.Clear();
        ApplyLargeFilter();
        await ScanLargeFilesAsync();
    }
}
