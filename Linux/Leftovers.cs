using PurgeWin.Services;

namespace Purge.Linux;

/// Data left in ~/.var/app (Flatpak) or ~/snap by an app that is no longer installed.
/// ~/.config and ~/.local/share are skipped: no reliable owner to match against.
static class Leftovers
{
    public static readonly (string Fr, string En) Title = ("Restes d’applications désinstallées", "Leftovers of removed apps");
    public static readonly (string Fr, string En) Explain = ("Données d’une application Flatpak ou Snap qui n’est plus installée. Vérifiez avant de supprimer.",
        "Data of a Flatpak or Snap app that is no longer installed. Review before removing.");

    public static bool Orphan(string home, string data, string path, string system = "/")
    {
        var name = Path.GetFileName(path);
        var parent = Path.GetDirectoryName(Path.GetFullPath(path));
        if (name.Length == 0 || name.StartsWith('.')) return false;
        if (parent == Path.GetFullPath(Path.Combine(home, ".var", "app")))
        {
            // No Flatpak installation found means unknown, not orphan.
            string[] installs = [Path.Combine(system, "var", "lib", "flatpak", "app"), Path.Combine(data, "flatpak", "app")];
            return installs.Any(Directory.Exists) && !installs.Any(r => Path.Exists(Path.Combine(r, name)));
        }
        if (parent == Path.GetFullPath(Path.Combine(home, "snap")))
            return Directory.Exists(Path.Combine(system, "snap")) && !Path.Exists(Path.Combine(system, "snap", name));
        return false;
    }

    public static IEnumerable<Item> Scan(string home, string data, IReadOnlyList<string> excluded, bool french,
        string system, CancellationToken token)
    {
        foreach (var dir in new[] { Path.Combine(home, ".var", "app"), Path.Combine(home, "snap") })
        {
            if (!ScanFiles.CanWalkRoot(dir)) continue;
            foreach (var app in ScanFiles.Entries(new(dir), token).OfType<DirectoryInfo>())
            {
                if (!Orphan(home, data, app.FullName, system) || Trash.IsExcluded(app.FullName, excluded)
                    || Trash.IsVault(home, app.FullName) || !UnixFile.TryRead(app.FullName, out var id)) continue;
                var size = FolderSizing.Measure(app.FullName, token);
                if (size.Bytes == 0) continue;
                yield return new(Page.Cache, french ? Title.Fr : Title.En,
                    app.FullName, size.Bytes, size.LastModified.ToUniversalTime(), id,
                    Eligible: !Trash.HasExcludedChild(app.FullName, excluded),
                    Detail: french ? Explain.Fr : Explain.En,
                    IsDir: true, Safe: false);
            }
        }
    }
}
