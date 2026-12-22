using System.Diagnostics;
using PurgeWin.Services;

namespace Purge.Linux;

static class Trash
{
    public static bool IsUnder(string path, string root)
    {
        if (!Path.IsPathFullyQualified(path) || !Path.IsPathFullyQualified(root)) return false;
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var normRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        return full.StartsWith(normRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    public static bool IsExcluded(string path, IReadOnlyList<string>? excluded)
    {
        if (excluded is not { Count: > 0 }) return false;
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        return excluded.Any(e => full == e || full.StartsWith(e + Path.DirectorySeparatorChar, StringComparison.Ordinal));
    }

    /// Same rule as Windows DeletionSafetyPolicy: keys, credentials and password
    /// vaults are never trashed, nor any folder that contains one.
    static readonly string[] VaultRelative =
    [
        ".ssh", ".gnupg", ".aws", ".kube", ".azure", ".pki", ".password-store",
        ".local/share/keyrings", ".config/1Password", ".config/Bitwarden", ".config/keepassxc",
        ".config/Proton Pass",
    ];

    public static bool IsVault(string home, string path)
    {
        var vaults = VaultRelative.Select(v => Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(home, v)))).ToList();
        return IsExcluded(path, vaults) || HasExcludedChild(path, vaults);
    }

    public static bool HasExcludedChild(string dir, IReadOnlyList<string>? excluded)
    {
        if (excluded is not { Count: > 0 }) return false;
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
        return excluded.Any(e => e == full || e.StartsWith(full + Path.DirectorySeparatorChar, StringComparison.Ordinal));
    }

    static bool RegularFile(string home, string path, out UnixFile id)
    {
        id = default;
        return Path.GetFullPath(path) == path && IsUnder(path, home)
            && !PathExpander.HasReparsePointAncestor(path) && !PathExpander.IsReparsePoint(path)
            && UnixFile.TryRead(path, out id) && File.Exists(path) &&
            (!OperatingSystem.IsLinux() || ((id.Mode & 0xf000) == 0x8000 && id.Links == 1 &&
                id.Owner == UnixFile.geteuid() && UnixFile.TryRead(home, out var root) && id.Mount == root.Mount));
    }

    static bool RegularDir(string home, string path, out UnixFile id)
    {
        id = default;
        return Path.GetFullPath(path) == path && IsUnder(path, home)
            && !PathExpander.HasReparsePointAncestor(path) && !PathExpander.IsReparsePoint(path)
            && UnixFile.TryRead(path, out id) && Directory.Exists(path) &&
            (!OperatingSystem.IsLinux() || ((id.Mode & 0xf000) == 0x4000 &&
                id.Owner == UnixFile.geteuid() && UnixFile.TryRead(home, out var root) && id.Mount == root.Mount));
    }

    public static bool Valid(string home, Item item, IReadOnlyList<string>? excluded = null)
    {
        var ex = excluded ?? [];
        if (!item.Eligible || item.Page is not (Page.Cache or Page.Dev or Page.Large or Page.Duplicates)
            || IsExcluded(item.Path, ex) || IsVault(home, item.Path)) return false;

        if (item.Ollama is { } model)
        {
            if (DevAndAi.IsOllamaRunning()) return false;
            if (model.AllPaths.Any(p => !RegularFile(home, p, out _) || IsExcluded(p, ex) || IsVault(home, p))) return false;
            var root = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(model.Manifest)))) ?? "";
            if (!Directory.Exists(Path.Combine(root, "manifests"))) root = DevAndAi.OllamaRoot(home, true);
            return DevAndAi.MatchesOllama(model, DevAndAi.ReadOllama(root, home, ex, default));
        }

        if (item.IsDir)
        {
            if (!RegularDir(home, item.Path, out var dirId) || dirId.Inode != item.Id.Inode || dirId.Mount != item.Id.Mount
                || HasExcludedChild(item.Path, ex)) return false;
            return item.Page switch
            {
                Page.Dev => DevAndAi.CanCleanDev(home, item, ex),
                Page.Cache => Leftovers.Orphan(home, new DesktopPaths(home, true).Data, item.Path),
                _ => true
            };
        }

        if (!RegularFile(home, item.Path, out var id) || id.Inode != item.Id.Inode || id.Mount != item.Id.Mount) return false;
        var file = new FileInfo(item.Path);
        return file.Length == item.Size && file.LastWriteTimeUtc == item.Modified &&
            (item.Page != Page.Duplicates || (item.Keeper != null && RegularFile(home, item.Keeper, out _) &&
                DuplicateFileVerifier.AreIdentical(item.Path, item.Keeper)));
    }

    public static async Task<bool> Move(string home, Item item, IReadOnlyList<string>? excluded = null)
    {
        if (!OperatingSystem.IsLinux() || Program.Capture != null || UnixFile.geteuid() == 0) return false;
        if (DesktopMeta.ResolveTool("gio") is not { } gio) return false;
        try
        {
            if (!Valid(home, item, excluded)) return false;
            if (item.Ollama is { } model)
            {
                if (ScanFiles.Hash(model.Manifest, new FileInfo(model.Manifest).Length, false, default) != model.Fingerprint)
                    return false;
                if (!await TrashOne(gio, model.Manifest)) return false;
                bool allOk = true;
                foreach (var blob in model.Exclusive)
                    if (!await TrashOne(gio, blob)) allOk = false;
                return allOk;
            }
            return await TrashOne(gio, item.Path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        { return false; }
    }

    /// Moves a batch. gio costs one process per call, so files go 50 at a time,
    /// each one validated just before. Returns what really left its folder.
    public static async Task<HashSet<Item>> MoveAll(string home, IReadOnlyList<Item> items, IReadOnlyList<string>? excluded,
        Action<int>? progress = null, CancellationToken token = default)
    {
        var moved = new HashSet<Item>();
        if (!OperatingSystem.IsLinux() || Program.Capture != null || UnixFile.geteuid() == 0
            || DesktopMeta.ResolveTool("gio") is not { } gio) return moved;
        int done = 0;
        foreach (var chunk in items.Chunk(50))
        {
            if (token.IsCancellationRequested) break;
            try
            {
                var files = chunk.Where(x => x.Ollama == null && Valid(home, x, excluded)).ToArray();
                if (files.Length > 0) await TrashOne(gio, files.Select(x => x.Path).ToArray());
                moved.UnionWith(files.Where(x => !Path.Exists(x.Path)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { }
            foreach (var model in chunk.Where(x => x.Ollama != null))
                if (!token.IsCancellationRequested && await Move(home, model, excluded)) moved.Add(model);
            progress?.Invoke(done += chunk.Length);
        }
        return moved;
    }

    static async Task<bool> TrashOne(string gio, params string[] paths)
    {
        var info = new ProcessStartInfo(gio) { ArgumentList = { "trash", "--" }, UseShellExecute = false };
        foreach (var path in paths) info.ArgumentList.Add(path);
        using var p = Process.Start(info);
        if (p == null) return false;
        await p.WaitForExitAsync();
        return p.ExitCode == 0;
    }
}
