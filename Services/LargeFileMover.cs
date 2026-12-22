using PurgeWin.Utilities;

namespace PurgeWin.Services;

internal static class LargeFileMover
{
    internal sealed record Source(string Path, long Length, DateTime Modified);
    internal sealed record Result(string Original, string? Copy, string? Error);

    internal static bool Allowed(string source, string folder, PathScope scope, IReadOnlyList<string> cloud)
    {
        if (DeletionSafetyPolicy.NormalizeTarget(source) is null || !scope.CanDelete(source)
            || DeletionSafetyPolicy.IsProtected(source) || DeletionSafetyPolicy.IsSystemPath(source)
            || PathExpander.IsReparsePoint(source) || PathExpander.HasReparsePointAncestor(source)
            || !ScanFiles.CanWalkRoot(folder) || DeletionSafetyPolicy.IsSystemPath(folder)
            || scope.Excluded.Any(p => PathScope.IsWithin(folder, p))
            || cloud.Any(p => PathScope.IsWithin(folder, p) || PathScope.IsWithin(source, p))) return false;
        string? root = Path.GetPathRoot(folder);
        if (root == null || root.Equals(Path.GetPathRoot(source), StringComparison.OrdinalIgnoreCase)) return false;
        var drive = new DriveInfo(root);
        return drive.IsReady && drive.DriveType is DriveType.Fixed or DriveType.Removable
            && drive.DriveFormat == "NTFS";
    }

    internal static string CopyUnique(Source item, string folder)
    {
        var source = new FileInfo(item.Path);
        if (source.Exists && (source.Attributes & (FileAttributes.System | FileAttributes.Encrypted | FileAttributes.ReadOnly)) != 0)
            throw new IOException(Loc.T("Fichier en lecture seule, chiffré ou système : laissé en place.",
                "Read-only, encrypted or system file: left in place."));
        if (!source.Exists || !ScanFiles.IsLocal(source.Attributes)
            || (source.Attributes & FileAttributes.ReparsePoint) != 0
            || source.Length != item.Length || source.LastWriteTime != item.Modified)
            throw new IOException(Loc.T("Fichier modifié ou indisponible.", "File changed or unavailable."));
        using var locked = source.Open(FileMode.Open, FileAccess.Read, FileShare.Read);
        for (int n = 1; n <= 1000; n++)
        {
            string name = n == 1 ? source.Name : $"{Path.GetFileNameWithoutExtension(source.Name)} ({n}){source.Extension}";
            var target = Path.Combine(folder, name);
            try { File.Copy(item.Path, target, overwrite: false); }
            catch (IOException ex) when ((ex.HResult & 0xffff) is 80 or 183) { continue; }
            return target;
        }
        throw new IOException(Loc.T("Trop de noms identiques.", "Too many matching names."));
    }

    internal static Result Move(Source item, string folder, PathScope scope, IReadOnlyList<string> cloud)
    {
        string? copy = null;
        try
        {
            if (!Allowed(item.Path, folder, scope, cloud))
                return new(item.Path, null, Loc.T("Choisissez un autre volume NTFS local, hors OneDrive.",
                    "Choose a different local NTFS volume outside OneDrive."));
            copy = CopyUnique(item, folder);
            using (var output = File.Open(copy, FileMode.Open, FileAccess.Write, FileShare.None))
                output.Flush(flushToDisk: true);
            using var held = File.Open(copy, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (!Allowed(item.Path, folder, scope, cloud) || held.Length != item.Length
                || !DuplicateFileVerifier.AreIdentical(item.Path, copy))
                return new(item.Path, copy, Loc.T("Copie non vérifiée, original conservé.", "Copy unverified, original retained."));
            return new(item.Path, copy, RecycleBin.MoveToRecycleBin(item.Path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new(item.Path, copy, ex.Message);
        }
    }
}
