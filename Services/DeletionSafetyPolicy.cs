using PurgeWin.Models;
using PurgeWin.Utilities;

namespace PurgeWin.Services;

public enum DeletionDecision { Allowed, NotInAllowlist, ProtectedLocation, ReparsePoint, Missing, TooYoung }

/// Port of DeletionSafetyPolicy.evaluate. Every App Caches removal goes
/// through Evaluate, which re-reads the allowlist from disk at delete time:
/// a path is allowed only when the catalog still expands to it (Folder mode)
/// or to its parent (Contents mode), and it is never a protected location.
public static class DeletionSafetyPolicy
{
    private static readonly Lazy<HashSet<string>> Protected = new(BuildProtected);
    private static readonly Lazy<string[]> ProtectedVaultPrefixes = new(BuildProtectedVaultPrefixes);
    private static readonly char[] InvalidNameChars = Path.GetInvalidFileNameChars();
    private static readonly HashSet<string> SystemRootNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Windows", "Program Files", "Program Files (x86)", "ProgramData",
        "$Recycle.Bin", "System Volume Information", "Recovery", "PerfLogs",
    };

    public static DeletionDecision Evaluate(string path, CatalogEntry entry)
    {
        var full = NormalizeTarget(path);
        if (full is null) return DeletionDecision.NotInAllowlist;

        if (!File.Exists(full) && !Directory.Exists(full)) return DeletionDecision.Missing;
        if (IsProtected(full)) return DeletionDecision.ProtectedLocation;
        if (PathExpander.IsReparsePoint(full) || PathExpander.HasReparsePointAncestor(full))
            return DeletionDecision.ReparsePoint;
        if (full.Count(c => c == '\\') < 3) return DeletionDecision.ProtectedLocation;

        var roots = entry.Paths.SelectMany(PathExpander.Expand)
            .Select(r => r.TrimEnd('\\'))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        switch (entry.CleanMode)
        {
            case CleanMode.Folder:
                return roots.Contains(full) ? DeletionDecision.Allowed : DeletionDecision.NotInAllowlist;
            case CleanMode.Contents:
                var parent = Path.GetDirectoryName(full)?.TrimEnd('\\');
                if (parent is null || !roots.Contains(parent)) return DeletionDecision.NotInAllowlist;
                if (entry.MinAgeHours > 0)
                {
                    try
                    {
                        var changed = FolderSizing.NewestChange(Directory.Exists(full) ? new DirectoryInfo(full) : new FileInfo(full));
                        if (changed > DateTime.Now.AddHours(-entry.MinAgeHours)) return DeletionDecision.TooYoung;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        return DeletionDecision.TooYoung; // age unknown: keep it
                    }
                }
                return DeletionDecision.Allowed;
        }
        return DeletionDecision.NotInAllowlist;
    }

    // The shell accepts wildcard lists and interprets trailing dots/spaces
    // differently from managed file APIs. Only accept unambiguous local paths.
    internal static string? NormalizeTarget(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Length <= 3 || !char.IsAsciiLetter(path[0])
            || path[1] != ':' || path[2] is not ('\\' or '/')) return null;
        // GetFullPath can silently trim an ambiguous component.
        var raw = path.Replace('/', '\\').TrimEnd('\\');
        if (raw.Length <= 3) return null;
        foreach (var part in raw[3..].Split('\\'))
        {
            if (part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ')
                || part.IndexOfAny(InvalidNameChars) >= 0) return null;
        }
        // An 8.3 alias (C:\PROGRA~1) would slip past the protected-path comparisons.
        if (raw.Contains('~') && (File.Exists(raw) || Directory.Exists(raw)))
        {
            var buffer = new char[32768];
            var length = GetLongPathName(raw, buffer, buffer.Length);
            if (length == 0 || length >= buffer.Length) return null;
            raw = new string(buffer, 0, (int)length);
        }
        return PathScope.Normalize(raw);
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "GetLongPathNameW",
        CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern uint GetLongPathName(string shortPath, char[] longPath, int length);

    public static bool IsProtected(string fullPath)
    {
        var normalized = NormalizeTarget(fullPath);
        if (normalized is null) return true;
        if (Protected.Value.Contains(normalized)) return true;
        // Moving a parent also moves every protected child, including
        // redirected user folders and vaults below shared vendor directories.
        var prefix = normalized + Path.DirectorySeparatorChar;
        if (Protected.Value.Any(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))) return true;
        if (ProtectedVaultPrefixes.Value.Any(v => PathScope.IsWithin(normalized, v)
            || v.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))) return true;
        // A removable drive can appear after the lazy protected-root snapshot.
        var root = Path.GetPathRoot(normalized);
        if (string.IsNullOrEmpty(root)) return true;
        return normalized.Equals(Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase)
            || SystemRootNames.Contains(Path.GetRelativePath(root, normalized));
    }

    /// <summary>Direct user-selected cleanup must never delete an operating
    /// system directory or its children. Catalog-approved cache locations
    /// have a separate exact-match policy in Evaluate.</summary>
    public static bool IsSystemPath(string fullPath)
    {
        var normalized = PathScope.Normalize(fullPath);
        if (normalized is null) return true;
        var root = Path.GetPathRoot(normalized);
        if (string.IsNullOrEmpty(root)) return true;
        var relative = Path.GetRelativePath(root, normalized);
        var first = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
        return SystemRootNames.Contains(first);
    }

    /// Never-delete roots across ALL drives: drive roots, Windows/Program Files/
    /// Recycle.Bin/System Volume Information on every drive, and user profile roots.
    private static HashSet<string> BuildProtected()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string[] perDriveProtected =
        [
            "Windows", "Program Files", "Program Files (x86)", "ProgramData",
            "$Recycle.Bin", "System Volume Information", "Recovery", "PerfLogs",
            "DEVS", "dev", "Projects", "Repos", "Source", "Users",
        ];
        foreach (var d in DriveInfo.GetDrives())
        {
            var root = d.RootDirectory.FullName.TrimEnd('\\');
            set.Add(root);
            foreach (var sub in perDriveProtected)
                set.Add(root + "\\" + sub);
        }
        Environment.SpecialFolder[] folders =
        [
            Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.ApplicationData,
            Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.CommonApplicationData,
            Environment.SpecialFolder.Windows, Environment.SpecialFolder.System, Environment.SpecialFolder.SystemX86,
            Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.Desktop,
            Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyVideos,
        ];
        foreach (var f in folders)
        {
            var p = Environment.GetFolderPath(f);
            if (!string.IsNullOrEmpty(p)) set.Add(p.TrimEnd('\\'));
        }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        set.Add(Path.Combine(home, "Downloads"));
        set.Add(Path.Combine(home, "AppData"));
        set.Add(Path.GetTempPath().TrimEnd('\\'));
        foreach (var envVar in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" })
        {
            var val = Environment.GetEnvironmentVariable(envVar);
            if (!string.IsNullOrWhiteSpace(val)) set.Add(val.TrimEnd('\\'));
        }
        return set;
    }

    /// Sensitive credential, cryptographic key, and password-vault trees: neither
    /// the folder nor any descendant inside it may ever be deleted by Purge.
    private static string[] BuildProtectedVaultPrefixes()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] raw =
        [
            Path.Combine(home, ".ssh"),
            Path.Combine(home, ".gnupg"),
            Path.Combine(home, ".aws"),
            Path.Combine(home, ".kube"),
            Path.Combine(home, ".azure"),
            Path.Combine(roaming, "Microsoft", "Crypto"),
            Path.Combine(roaming, "Microsoft", "Protect"),
            Path.Combine(roaming, "Microsoft", "Credentials"),
            Path.Combine(local, "Microsoft", "Credentials"),
            Path.Combine(local, "Microsoft", "Vault"),
            Path.Combine(local, "1Password"),
            Path.Combine(roaming, "1Password"),
            Path.Combine(roaming, "Bitwarden"),
            Path.Combine(roaming, "KeePass"),
            Path.Combine(local, "Proton", "Proton Pass"),
        ];
        return raw.Select(PathScope.Normalize).Where(p => p is not null).Cast<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static string Describe(DeletionDecision decision) => decision switch
    {
        DeletionDecision.Allowed => Loc.T("Autorisé", "Allowed"),
        DeletionDecision.NotInAllowlist => Loc.T("Ignoré par sécurité : hors de la liste autorisée", "Skipped for safety: not in allowlist"),
        DeletionDecision.ProtectedLocation => Loc.T("Ignoré par sécurité : emplacement protégé", "Skipped for safety: protected location"),
        DeletionDecision.ReparsePoint => Loc.T("Ignoré par sécurité : lien ou jonction", "Skipped for safety: symlink or junction"),
        DeletionDecision.Missing => Loc.T("Déjà supprimé", "Already removed"),
        DeletionDecision.TooYoung => Loc.T("Modifié récemment, conservé", "Recently modified, kept"),
        _ => Loc.T("Refusé par sécurité", "Refused for safety"),
    };
}
