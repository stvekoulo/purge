using System.Runtime.InteropServices;
using PurgeWin.Services;

namespace Purge.Linux;

sealed class DesktopPaths(string home, bool system)
{
    [DllImport("libc")] static extern IntPtr realpath(string path, IntPtr unused);
    [DllImport("libc")] static extern void free(IntPtr memory);

    // Only resolve the trusted account root. Reject links below it while scanning.
    public static string Home()
    {
        var path = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!OperatingSystem.IsLinux()) return path;
        var ptr = realpath(path, IntPtr.Zero);
        if (ptr == IntPtr.Zero) throw new IOException(path);
        try
        {
            var value = Marshal.PtrToStringUTF8(ptr);
            return value is { Length: > 1 } ? value : throw new IOException(path);
        }
        finally { free(ptr); }
    }

    public static string Distribution()
    {
        if (OperatingSystem.IsLinux() && File.Exists("/etc/os-release"))
            try { return File.ReadLines("/etc/os-release").First(l => l.StartsWith("PRETTY_NAME="))[12..].Trim('"'); }
            catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException) { }
        return "Linux";
    }

    string? Env(string key) => system ? Environment.GetEnvironmentVariable(key) : null;
    string Resolve(string key, string fallback)
    {
        var raw = Env(key);
        if (string.IsNullOrEmpty(raw) || !Path.IsPathFullyQualified(raw)) return Path.Combine(home, fallback);
        var account = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (raw.StartsWith(account + "/")) raw = Path.Combine(home, raw[(account.Length+1)..]);
        return Path.GetFullPath(raw);
    }
    public string Config => Resolve("XDG_CONFIG_HOME", ".config");
    public string Cache => Resolve("XDG_CACHE_HOME", ".cache");
    public string Data => Resolve("XDG_DATA_HOME", ".local/share");
    public bool UnderHome(string path) => Path.GetFullPath(path).StartsWith(home + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    public bool Reserved(string path) => new[] { Cache, Config, Data, Path.Combine(home, "snap") }
        .Any(root => Path.TrimEndingDirectorySeparator(root) == path);
    public IEnumerable<(string, Page)> Launchers()
    {
        yield return (Path.Combine(Data, "applications"), Page.Apps);
        yield return (Path.Combine(Config, "autostart"), Page.Startup);
        yield return (Path.Combine(Data, "flatpak/exports/share/applications"), Page.Apps);
        if (!system) yield break;
        foreach (string key in new[]{"XDG_DATA_DIRS", "XDG_CONFIG_DIRS"})
        {
            bool app = key == "XDG_DATA_DIRS";
            string fallback = app ? "/usr/local/share:/usr/share" : "/etc/xdg";
            string dirs = Env(key) is { Length: > 0 } value ? value : fallback;
            foreach (string dir in dirs.Split(':').Where(Path.IsPathFullyQualified))
                yield return (Path.Combine(dir, app ? "applications" : "autostart"), app ? Page.Apps : Page.Startup);
        }
        yield return ("/var/lib/flatpak/exports/share/applications", Page.Apps);
        yield return ("/var/lib/snapd/desktop/applications", Page.Apps);
    }

    // Flatpak exports symlinks. Accept only launchers resolved inside the installation,
    // for display only. The file is never executed.
    public static IEnumerable<FileInfo> Shortcuts(string dir, CancellationToken token)
    {
        foreach (var file in ScanFiles.Entries(new(dir), token).OfType<FileInfo>()) yield return file;
        const string suffix = "/flatpak/exports/share/applications";
        if (!dir.EndsWith(suffix, StringComparison.Ordinal)) yield break;
        var prefix = dir[..^suffix.Length] + "/flatpak/app/";
        FileInfo[] files;
        try { files = new DirectoryInfo(dir).GetFiles("*.desktop"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { yield break; }
        foreach (var f in files)
        {
            token.ThrowIfCancellationRequested();
            FileInfo? target;
            try
            {
                if (f.LinkTarget == null) continue;
                target = f.ResolveLinkTarget(true) as FileInfo;
                if (target == null || !target.Exists || !target.FullName.StartsWith(prefix, StringComparison.Ordinal)
                    || PathExpander.HasReparsePointAncestor(target.FullName) || PathExpander.IsReparseLink(target)) continue;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            yield return target;
        }
    }

    public IEnumerable<(string Dir, string Label)> Sandboxes(CancellationToken token)
    {
        var flat = Path.Combine(home, ".var/app");
        var snap = Path.Combine(home, "snap");
        foreach (var dir in new[] { flat, snap })
        {
            if (!ScanFiles.CanWalkRoot(dir)) continue;
            foreach (var app in ScanFiles.Entries(new(dir), token).OfType<DirectoryInfo>())
            {
                if (dir == flat) yield return (Path.Combine(app.FullName, "cache"), "Flatpak · " + app.Name);
                else
                    foreach (var rev in ScanFiles.Entries(app, token).OfType<DirectoryInfo>())
                        if (rev.Name == "common" || rev.Name.All(char.IsAsciiDigit))
                            yield return (Path.Combine(rev.FullName, ".cache"), "Snap · " + app.Name);
            }
        }
    }
}
