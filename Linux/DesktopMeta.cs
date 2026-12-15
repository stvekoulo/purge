using System.Collections.Concurrent;
using Avalonia.Media.Imaging;
using PurgeWin.Services;

namespace Purge.Linux;

static class DesktopMeta
{
    static readonly ConcurrentDictionary<string, Bitmap?> IconCache = new(StringComparer.Ordinal);
    static readonly string[] TrustedBins = ["/usr/bin", "/bin", "/usr/local/bin"];

    public static string? ResolveTool(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Contains('/') || name.Contains('\\')) return null;
        foreach (var dir in TrustedBins)
        {
            var candidate = Path.Combine(dir, name);
            if (File.Exists(candidate)) return candidate;
        }
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(pathEnv)) return null;
        foreach (var dir in pathEnv.Split(':', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!Path.IsPathFullyQualified(dir)) continue;
            var candidate = Path.Combine(dir, name);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    public static (string? Name, string? Icon) ParseDesktopEntry(string[] lines, bool french)
    {
        string? nameFr = null, name = null, icon = null;
        foreach (var line in lines)
        {
            if (french && line.StartsWith("Name[fr]=", StringComparison.Ordinal)) nameFr = line[9..].Trim();
            else if (line.StartsWith("Name=", StringComparison.Ordinal)) name = line[5..].Trim();
            else if (line.StartsWith("Icon=", StringComparison.Ordinal)) icon = line[5..].Trim();
        }
        return (!string.IsNullOrWhiteSpace(nameFr) ? nameFr : name, string.IsNullOrWhiteSpace(icon) ? null : icon);
    }

    public static string? ResolveIconPath(string? iconName, DesktopPaths paths)
    {
        if (string.IsNullOrWhiteSpace(iconName)) return null;
        if (Path.IsPathFullyQualified(iconName))
            return IsRasterIcon(iconName) && File.Exists(iconName) ? iconName : null;

        string[] bases =
        [
            Path.Combine(paths.Data, "icons", "hicolor"),
            Path.Combine(paths.Data, "flatpak", "exports", "share", "icons", "hicolor"),
            "/var/lib/flatpak/exports/share/icons/hicolor",
            "/usr/share/icons/hicolor",
            "/usr/share/icons/Adwaita",
            "/usr/share/icons/breeze",
        ];
        string[] sizes = ["64x64", "128x128", "48x48", "256x256", "32x32"];
        foreach (var root in bases)
        {
            foreach (var size in sizes)
            {
                var png = Path.Combine(root, size, "apps", iconName + ".png");
                if (File.Exists(png)) return png;
            }
        }
        foreach (var dir in new[] { Path.Combine(paths.Data, "icons"), "/usr/share/pixmaps" })
        {
            var png = Path.Combine(dir, iconName + ".png");
            if (File.Exists(png)) return png;
        }
        return null;
    }

    static bool IsRasterIcon(string path) => Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".webp";

    public static Bitmap? LoadIcon(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        return IconCache.GetOrAdd(path, p =>
        {
            try { return File.Exists(p) ? new Bitmap(p) : null; }
            catch { return null; }
        });
    }

    public static (long Bytes, int Count) MeasureTrash(string dataDir, CancellationToken token = default)
    {
        var filesDir = Path.Combine(dataDir, "Trash", "files");
        if (!ScanFiles.CanWalkRoot(filesDir)) return (0, 0);
        long bytes = 0;
        int count = 0;
        foreach (var entry in ScanFiles.Entries(new(filesDir), token))
        {
            count++;
            try { bytes += FolderSizing.MeasureEntry(entry, token); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return (bytes, count);
    }

    public static (string Tool, string[] Args)? ResolveSoftwareCenter(string desktopId)
    {
        if (ResolveTool("gnome-software") is { } gnome)
            return (gnome, ["--details=" + desktopId + ".desktop"]);
        if (ResolveTool("plasma-discover") is { } discover)
            return (discover, ["--application", "appstream://" + Uri.EscapeDataString(desktopId)]);
        if (ResolveTool("cosmic-store") is { } cosmic)
            return (cosmic, [desktopId]);
        if (ResolveTool("pamac-manager") is { } pamac)
            return (pamac, ["--details=" + desktopId]);
        if (ResolveTool("gio") is { } gio)
            return (gio, ["open", "appstream://" + Uri.EscapeDataString(desktopId)]);
        return null;
    }
}
