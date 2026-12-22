using PurgeWin.Services;

namespace Purge.Linux;

enum Page { Home, Cache, Dev, Large, Duplicates, Apps, Startup, Settings, About }

record Item(
    Page Page,
    string Title,
    string Path,
    long Size,
    DateTime Modified,
    UnixFile Id = default,
    string? Keeper = null,
    bool Eligible = false,
    bool Disabled = false,
    string? Detail = null,
    LargeKind Kind = LargeKind.Other,
    bool IsDir = false,
    string? ProjectRoot = null,
    string? IconPath = null,
    string? GroupId = null,
    OllamaEntry? Ollama = null,
    bool Safe = true);

record Inventory(List<Item> Rows, long Capacity, long Free, int Skipped, long TrashBytes = 0, int TrashCount = 0)
{
    public Dictionary<string, long> Folders { get; init; } = new();

    public bool SwapKeeper(Item chosen)
    {
        if (chosen.Page != Page.Duplicates || chosen.GroupId == null || chosen.Keeper == null) return false;
        int chosenIdx = Rows.IndexOf(chosen);
        int keeperIdx = Rows.FindIndex(x => x.Page == Page.Large && x.Path == chosen.Keeper);
        if (chosenIdx < 0 || keeperIdx < 0) return false;

        var oldKeeper = Rows[keeperIdx];
        Rows[keeperIdx] = oldKeeper with { Page = Page.Duplicates, Keeper = chosen.Path, Eligible = true, GroupId = chosen.GroupId };
        Rows[chosenIdx] = chosen with { Page = Page.Large, Keeper = null, Eligible = false, GroupId = null };
        for (int i = 0; i < Rows.Count; i++)
        {
            if (Rows[i].Page == Page.Duplicates && Rows[i].GroupId == chosen.GroupId && i != keeperIdx)
                Rows[i] = Rows[i] with { Keeper = chosen.Path };
        }
        return true;
    }

    /// The same results after a move to Trash, so the list stays usable without a new scan.
    public Inventory Without(IReadOnlySet<Item> moved)
    {
        var folders = new Dictionary<string, long>(Folders, StringComparer.Ordinal);
        foreach (var item in moved)
            for (string? dir = item.IsDir ? item.Path : Path.GetDirectoryName(item.Path); dir != null; dir = Path.GetDirectoryName(dir))
                if (folders.TryGetValue(dir, out var size)) folders[dir] = Math.Max(0, size - item.Size);
        var rows = Rows.Where(x => !moved.Contains(x)).ToList();
        // A kept file whose last copy is gone is an ordinary file again.
        var kept = rows.Select(x => x.Keeper).ToHashSet();
        var alone = moved.Select(x => x.Keeper).Where(x => x != null && !kept.Contains(x)).ToHashSet();
        for (int i = 0; i < rows.Count; i++)
            if (rows[i].Page == Page.Large && alone.Contains(rows[i].Path)) rows[i] = rows[i] with { Eligible = true };
        return this with { Rows = rows, Folders = folders, TrashBytes = TrashBytes + moved.Sum(x => x.Size), TrashCount = TrashCount + moved.Count };
    }
}
