namespace PurgeWin.Services;

/// <summary>Recheck duplicate candidates immediately before recycling one.
/// A failed comparison is never permission to delete.</summary>
public static class DuplicateFileVerifier
{
    public static bool AreIdentical(string candidate, string keeper)
    {
        try
        {
            if (PathScope.Normalize(candidate)?.Equals(PathScope.Normalize(keeper), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) != false)
                return false;
            if (!ScanFiles.IsLocal(File.GetAttributes(candidate)) || !ScanFiles.IsLocal(File.GetAttributes(keeper)))
                return false;
            if (PathExpander.IsReparsePoint(keeper) || PathExpander.HasReparsePointAncestor(keeper))
                return false;
            using var first = new FileStream(candidate, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var second = new FileStream(keeper, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (first.Length != second.Length) return false;

            var firstBuffer = new byte[65536];
            var secondBuffer = new byte[65536];
            int read;
            while ((read = first.Read(firstBuffer, 0, firstBuffer.Length)) != 0)
            {
                second.ReadExactly(secondBuffer.AsSpan(0, read));
                if (!firstBuffer.AsSpan(0, read).SequenceEqual(secondBuffer.AsSpan(0, read))) return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// An empty keeper blocks recycling if the intended remaining copy vanished.
    /// Explicit selection of every member is still a manual removal.
    public static Dictionary<string, string> ResolveKeepers(
        IEnumerable<(string Path, string? GroupId, bool IsSelected)> items)
    {
        var result = new Dictionary<string, string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var group in items.Where(i => !string.IsNullOrEmpty(i.GroupId))
                     .GroupBy(i => i.GroupId!, StringComparer.OrdinalIgnoreCase))
        {
            var retained = group.Where(i => !i.IsSelected).ToArray();
            if (retained.Length == 0 && group.Count() > 1) continue;
            var keeper = retained.FirstOrDefault(i => File.Exists(i.Path)).Path ?? "";
            foreach (var selected in group.Where(i => i.IsSelected))
                result[PathScope.Normalize(selected.Path) ?? selected.Path] = keeper;
        }
        return result;
    }
}
