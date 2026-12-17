namespace Purge.Linux;

/// Caches of an open app can be rewritten while trashed. Read /proc/*/comm
/// (15-char names) and skip those caches instead of killing anything.
static class RunningApps
{
    static readonly Dictionary<string, string[]> Processes = new(StringComparer.Ordinal)
    {
        ["chrome"] = ["chrome"], ["chromium"] = ["chromium", "chromium-browse"],
        ["firefox"] = ["firefox", "firefox-bin"], ["brave"] = ["brave"], ["edge"] = ["msedge"],
        ["vivaldi"] = ["vivaldi-bin"], ["opera"] = ["opera"], ["zen"] = ["zen", "zen-bin"],
        ["librewolf"] = ["librewolf"], ["vscode"] = ["code"], ["cursor"] = ["cursor"],
        ["jetbrains"] = ["idea", "pycharm", "webstorm", "clion", "rider", "goland", "rustrover", "phpstorm"], ["discord"] = ["Discord"], ["slack"] = ["slack"],
        ["spotify"] = ["spotify"], ["obsidian"] = ["obsidian"], ["steam"] = ["steam", "steamwebhelper"],
    };

    public static HashSet<string> Names(string procRoot = "/proc")
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(procRoot))
                if (Path.GetFileName(dir).All(char.IsAsciiDigit))
                    try { names.Add(File.ReadAllText(Path.Combine(dir, "comm")).TrimEnd('\n')); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return names;
    }

    /// Catalog cache ids whose app is running now.
    public static HashSet<string> Busy(IEnumerable<string> ids, string procRoot = "/proc")
    {
        var wanted = ids.Where(Processes.ContainsKey).ToHashSet(StringComparer.Ordinal);
        if (wanted.Count == 0) return wanted;
        var names = Names(procRoot);
        wanted.RemoveWhere(id => !Processes[id].Any(names.Contains));
        return wanted;
    }

    /// Cache rows only carry the localized title. Map it back to its catalog id.
    public static string? CacheId(Item item) => item.Page != Page.Cache ? null
        : LinuxCatalog.Caches.FirstOrDefault(c => c.TitleFr == item.Title || c.TitleEn == item.Title)?.Id;
}
