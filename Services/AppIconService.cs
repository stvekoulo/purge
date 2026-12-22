using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace PurgeWin.Services;

/// Resolves, extracts, and caches high-fidelity Windows application icons.
public static class AppIconService
{
    private const int IconSize = 64; // Rows show 32-40 px: still sharp at 150-200 % display scale.

    private static readonly string CacheDir = Path.Combine(AppData.Folder, "AppIcons");

    // Whole words of an application name, joined pairs included ("Android Studio" -> androidstudio).
    private static readonly Dictionary<string, string> BrandAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["githubdesktop"] = "github", ["github"] = "github", ["git"] = "git",
        ["chrome"] = "googlechrome", ["firefox"] = "firefox", ["brave"] = "brave", ["opera"] = "opera",
        ["zen"] = "zenbrowser", ["spotify"] = "spotify", ["discord"] = "discord",
        ["telegram"] = "telegram", ["whatsapp"] = "whatsapp", ["slack"] = "slack",
        ["notion"] = "notion", ["figma"] = "figma", ["docker"] = "docker", ["python"] = "python",
        ["androidstudio"] = "androidstudio", ["zoom"] = "zoom", ["insomnia"] = "insomnia",
        ["cursor"] = "cursor", ["ollama"] = "ollama", ["dropbox"] = "dropbox", ["1password"] = "1password",
    };

    private static readonly object ShortcutGate = new();
    private static (DateTime Read, List<(string Name, string Path)> Items) _shortcuts = (default, []);

    static AppIconService()
    {
        try
        {
            Directory.CreateDirectory(CacheDir);
            // Icons change with application updates, and removed applications leave theirs behind.
            foreach (var file in new DirectoryInfo(CacheDir).EnumerateFiles("*.png"))
                if (file.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-60)) file.Delete();
        }
        catch { }
    }

    public static string? GetAppIconPath(string appKey, string appName, string? displayIcon, string? installLoc)
    {
        string cachedPng = Path.Combine(CacheDir, $"{ComputeHash($"{IconSize}|{appKey}|{appName}|{displayIcon}")}.png");
        if (File.Exists(cachedPng)) return cachedPng;

        // 1. Extract from DisplayIcon registry entry
        if (!string.IsNullOrWhiteSpace(displayIcon))
        {
            var (iconPath, index) = ParseIconLocation(displayIcon);
            if (TryExtractAndSave(iconPath, index, cachedPng)) return cachedPng;
        }

        // 2. Extract from InstallLocation executable
        if (!string.IsNullOrWhiteSpace(installLoc) && Directory.Exists(installLoc))
        {
            var exe = FindMainExe(installLoc, appName);
            if (exe != null && TryExtractAndSave(exe, 0, cachedPng)) return cachedPng;
        }

        // 3. Extract from Start Menu shortcut (.lnk)
        var lnk = FindStartMenuShortcut(appName);
        if (lnk != null && TryExtractAndSave(lnk, 0, cachedPng)) return cachedPng;

        // 4. Fallback: Check BrandIcons catalogue
        return FindBrandIcon(appName);
    }

    private static string? FindBrandIcon(string appName)
    {
        var words = Regex.Split(appName.ToLowerInvariant(), @"[^\p{L}\p{N}]+").Where(w => w.Length > 0).ToArray();
        return words.Concat(words.Zip(words.Skip(1), (a, b) => a + b))
            .Select(word => BrandAliases.TryGetValue(word, out var icon) ? BrandIconResolver.Resolve(icon) : null)
            .FirstOrDefault(path => path != null);
    }

    /// Splits "C:\App\app.exe,3" into its file and icon index (a negative index is a resource id).
    internal static (string Path, int Index) ParseIconLocation(string raw)
    {
        var text = raw.Trim();
        int comma = text.LastIndexOf(','), index = 0;
        if (comma > 2 && int.TryParse(text[(comma + 1)..].Trim('"', ' '), out index)) text = text[..comma];
        return (Environment.ExpandEnvironmentVariables(text.Trim('"', ' ')), index);
    }

    private static bool TryExtractAndSave(string sourcePath, int index, string targetPng)
    {
        try
        {
            if (Path.GetExtension(sourcePath).Equals(".lnk", StringComparison.OrdinalIgnoreCase))
                (sourcePath, index) = ResolveShortcut(sourcePath);
            if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath)) return false;
            if (Path.GetExtension(sourcePath).Equals(".png", StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(sourcePath, targetPng, true);
                return true;
            }
            using var icon = ExtractIcon(sourcePath, index) ?? Icon.ExtractAssociatedIcon(sourcePath);
            if (icon == null) return false;
            using var bitmap = icon.ToBitmap();
            bitmap.Save(targetPng, ImageFormat.Png);
            return true;
        }
        catch { return false; }
    }

    private static Icon? ExtractIcon(string path, int index)
    {
        try { return Icon.ExtractIcon(path, index, IconSize) ?? (index == 0 ? null : Icon.ExtractIcon(path, 0, IconSize)); }
        catch (Exception ex) when (ex is IOException or ArgumentException) { return null; }
    }

    private static (string Path, int Index) ResolveShortcut(string lnk)
    {
        object? shell = null, link = null;
        try
        {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!);
            link = ((dynamic)shell!).CreateShortcut(lnk);
            var icon = ParseIconLocation((string)((dynamic)link!).IconLocation);
            return File.Exists(icon.Path) ? icon : ((string)((dynamic)link).TargetPath, 0);
        }
        finally
        {
            foreach (var item in new[] { link, shell })
                if (item != null && Marshal.IsComObject(item)) Marshal.FinalReleaseComObject(item);
        }
    }

    private static string? FindMainExe(string dir, string appName)
    {
        try
        {
            string cleanName = Normalize(appName);
            var exes = Directory.GetFiles(dir, "*.exe", SearchOption.TopDirectoryOnly)
                .Where(e => !Regex.IsMatch(Path.GetFileName(e), "^(unins|uninstall|setup|update|crash)", RegexOptions.IgnoreCase))
                .Select(e => (Name: Normalize(Path.GetFileNameWithoutExtension(e)), Path: e)).ToList();
            return exes.FirstOrDefault(e => e.Name.Length > 0 && e.Name == cleanName).Path
                ?? exes.Where(e => e.Name.Length >= 3 && cleanName.Contains(e.Name)).MaxBy(e => e.Name.Length).Path
                ?? exes.MaxBy(e => new FileInfo(e.Path).Length).Path;
        }
        catch { return null; }
    }

    private static string? FindStartMenuShortcut(string appName)
    {
        string cleanName = Normalize(appName);
        if (cleanName.Length == 0) return null;
        var links = StartMenuShortcuts();
        return links.FirstOrDefault(l => l.Name == cleanName).Path
            // Versions and editions differ between the two names ("Blender 4.2" / "blender").
            ?? links.Where(l => l.Name.Length >= 4 && cleanName.Contains(l.Name)).MaxBy(l => l.Name.Length).Path
            ?? (cleanName.Length < 4 ? null : links.Where(l => l.Name.StartsWith(cleanName)).MinBy(l => l.Name.Length).Path);
    }

    // One Start menu listing serves a whole scan instead of one per application.
    private static List<(string Name, string Path)> StartMenuShortcuts()
    {
        lock (ShortcutGate)
        {
            if (DateTime.UtcNow - _shortcuts.Read < TimeSpan.FromMinutes(1)) return _shortcuts.Items;
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
            var items = new[] { Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.Programs }
                .Select(Environment.GetFolderPath).Where(Directory.Exists)
                .SelectMany(d => Directory.EnumerateFiles(d, "*.lnk", options))
                .Select(l => (Normalize(Path.GetFileNameWithoutExtension(l)), l)).ToList();
            _shortcuts = (DateTime.UtcNow, items);
            return items;
        }
    }

    private static string Normalize(string text) =>
        new(text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private static string ComputeHash(string text) =>
        Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}
