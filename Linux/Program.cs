using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using System.Diagnostics;
using System.Text.Json;
using PurgeWin.Services;

namespace Purge.Linux;

class Program : Application
{
    public static string? Capture;
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--self-test"]) return Checks.Run();
        if (args is ["--scheduled-clean"]) return Schedule.Run();
        if (args is ["--capture", var dir]) Capture = Path.GetFullPath(dir);
        if (Capture == null && (!OperatingSystem.IsLinux() || UnixFile.geteuid() == 0))
        {
            Console.Error.WriteLine("Run Purge as a regular Linux desktop user.");
            return 1;
        }
        return AppBuilder.Configure<Program>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
    }
    public override void Initialize() => Styles.Add(new FluentTheme());
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime life) life.MainWindow = new Shell();
        base.OnFrameworkInitializationCompleted();
    }
}

record Cleanup(DateTime Time, int Files, long Bytes);

sealed class Preferences
{
    public bool FollowSystem { get; set; }
    public bool Light { get; set; }
    public bool French { get; set; } = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fr";
    public int ReminderDays { get; set; }
    public DateTime NextReminder { get; set; }
    public List<Cleanup> Totals { get; set; } = [];
    public int Days { get; set; } = 7;
    public int Limit { get; set; } = 100;
    public List<string> History { get; set; } = [];
    public List<string> ExcludedPaths { get; set; } = [];
    public bool AutoCheckUpdates { get; set; }
    public int ScheduleDays { get; set; }

    static readonly string FileName = Path.Combine(new DesktopPaths(DesktopPaths.Home(), true).Config,
        "purge-linux", "settings.json");

    public static Preferences Load()
    {
        if (Program.Capture != null) return new() { French = true };
        try
        {
            var p = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FileName));
            if (p?.Days is 7 or 30 or 90 && p.Limit is 10 or 100 or 500 && p.History != null && p.Totals != null && p.ReminderDays is 0 or 7 or 30 or 90 && p.ScheduleDays is 0 or 7 or 30)
            {
                p.ExcludedPaths = (p.ExcludedPaths ?? [])
                    .Where(Path.IsPathFullyQualified)
                    .Select(x => Path.TrimEndingDirectorySeparator(Path.GetFullPath(x)))
                    .Distinct(StringComparer.Ordinal).ToList();
                return p;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return new();
    }

    public bool Save()
    {
        if (Program.Capture != null) return true;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
            string tmp = FileName + "." + Guid.NewGuid();
            File.WriteAllText(tmp, JsonSerializer.Serialize(this));
            File.Move(tmp, FileName, true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}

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

    static async Task<bool> TrashOne(string gio, string path)
    {
        using var p = Process.Start(new ProcessStartInfo(gio)
            { ArgumentList = { "trash", "--", path }, UseShellExecute = false });
        if (p == null) return false;
        await p.WaitForExitAsync();
        return p.ExitCode == 0;
    }
}
