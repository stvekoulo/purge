using System.Runtime.InteropServices;
using PurgeWin.Models;
using PurgeWin.Utilities;

namespace PurgeWin.Services;

/// <summary>Executes safe, reversible Windows maintenance tasks (DNS flush,
/// Explorer thumbnail cache refresh, Microsoft Store cache, stale app updaters).
/// Background workers return pure value tuples so ObservableObject properties are
/// only mutated on the UI thread.</summary>
public static class MaintenanceRunner
{
    [DllImport("dnsapi.dll", EntryPoint = "DnsFlushResolverCache")]
    private static extern bool DnsFlushResolverCache();

    private sealed record TaskOutcome(long Freed, bool Ok, string ResultFr, string ResultEn);

    /// Moves within the user's scope and counts what the Recycle Bin refused.
    private sealed class Tally(PathScope scope)
    {
        public long Freed;
        public int Moved, Failed;

        public void Recycle(string path, long size)
        {
            if (!scope.CanDelete(path)) return; // excluded path or another drive
            if (RecycleBin.MoveToRecycleBin(path, size) is null) { Freed += size; Moved++; }
            else Failed++;
        }

        public TaskOutcome Result(string doneFr, string doneEn) => Failed == 0
            ? new(Freed, true, doneFr, doneEn)
            : new(Freed, false, Failed == 1 ? "1 élément n’a pas pu aller dans la Corbeille" : $"{Failed} éléments n’ont pas pu aller dans la Corbeille",
                $"{Failed} item{(Failed == 1 ? "" : "s")} could not go to the Recycle Bin");
    }

    public static List<MaintenanceTaskItem> CreateDefaultTasks() =>
    [
        new()
        {
            Id = "flush-dns",
            Glyph = "\uE774",
            TitleFr = "Vider le cache DNS Windows",
            TitleEn = "Flush Windows DNS Cache",
            DescriptionFr = "Efface les adresses de sites gardées en mémoire par Windows, pour corriger un site devenu inaccessible.",
            DescriptionEn = "Clears the site addresses Windows keeps in memory, to fix a website that no longer opens.",
        },
        new()
        {
            Id = "refresh-thumbnails",
            Glyph = "\uEB9F",
            TitleFr = "Régénérer le cache de miniatures de l'Explorateur",
            TitleEn = "Refresh Explorer Thumbnail Cache",
            DescriptionFr = "Envoie à la Corbeille les miniatures enregistrées, pour corriger des aperçus faux ou vides. Celles en cours d'utilisation restent en place.",
            DescriptionEn = "Moves saved thumbnails to the Recycle Bin to fix wrong or blank previews. Thumbnails in use stay in place.",
        },
        new()
        {
            Id = "store-cache",
            Glyph = "\uE719",
            TitleFr = "Nettoyer le cache local du Microsoft Store",
            TitleEn = "Clean Microsoft Store Local Cache",
            DescriptionFr = "Envoie à la Corbeille les fichiers temporaires du Microsoft Store, sans toucher à vos applications.",
            DescriptionEn = "Moves temporary Microsoft Store files to the Recycle Bin without affecting your apps.",
        },
        new()
        {
            Id = "stale-updaters",
            Glyph = "\uE896",
            TitleFr = "Supprimer les installeurs de mise à jour gardés",
            TitleEn = "Clean Up Leftover Update Installers",
            DescriptionFr = "Envoie à la Corbeille les installeurs que des applications ont téléchargés pour se mettre à jour. Une mise à jour pas encore installée sera retéléchargée.",
            DescriptionEn = "Moves the installers apps downloaded to update themselves to the Recycle Bin. An update that is not installed yet is downloaded again.",
        },
    ];

    public static async Task<(long FreedBytes, bool Success)> RunTaskAsync(MaintenanceTaskItem task, PathScope scope)
    {
        var taskId = task.Id;
        task.IsRunning = true;
        try
        {
            var outcome = await Task.Run(() => taskId switch
            {
                "flush-dns" => RunFlushDns(),
                "refresh-thumbnails" => RunThumbnailRefresh(new Tally(scope)),
                "store-cache" => RunStoreCacheClean(new Tally(scope)),
                "stale-updaters" => RunStaleUpdatersClean(new Tally(scope)),
                _ => new TaskOutcome(0L, false, "", ""),
            });
            task.LastSucceeded = outcome.Ok;
            task.LastResultFr = outcome.ResultFr;
            task.LastResultEn = outcome.ResultEn;
            return (outcome.Freed, outcome.Ok);
        }
        finally
        {
            task.IsRunning = false;
        }
    }

    private static TaskOutcome RunFlushDns()
    {
        try
        {
            bool ok = DnsFlushResolverCache();
            return new(
                0,
                ok,
                ok ? "✓ Cache DNS vidé avec succès" : "Service Client DNS indisponible",
                ok ? "✓ DNS cache flushed successfully" : "DNS Client service unavailable");
        }
        catch
        {
            return new(0, false, "Impossible de vider le cache DNS", "Could not flush DNS cache");
        }
    }

    private static TaskOutcome RunThumbnailRefresh(Tally tally)
    {
        var explorerDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "Windows", "Explorer");
        if (!Directory.Exists(explorerDir))
            return new(0, true, "✓ Aucun cache de miniatures superflu", "✓ No stale thumbnail cache found");

        foreach (var file in Directory.EnumerateFiles(explorerDir, "thumbcache_*.db"))
        {
            try
            {
                var len = new FileInfo(file).Length;
                if (len == 0) continue;
                using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                tally.Recycle(file, len);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* locked by Explorer: kept */ }
        }
        var (freed, moved) = (tally.Freed, tally.Moved);
        return tally.Result(
            moved > 0
                ? $"✓ {moved} fichier{(moved == 1 ? "" : "s")} nettoyé{(moved == 1 ? "" : "s")} ({ByteFormatter.Format(freed)})"
                : "✓ Miniatures actives déjà propres (fichiers ouverts conservés)",
            moved > 0
                ? $"✓ {moved} file{(moved == 1 ? "" : "s")} cleaned ({ByteFormatter.Format(freed)})"
                : "✓ Active thumbnails already clean (in-use files kept)");
    }

    private static TaskOutcome RunStoreCacheClean(Tally tally)
    {
        var storeCache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Packages", "Microsoft.WindowsStore_8wekyb3d8bbwe", "LocalCache");
        if (!Directory.Exists(storeCache))
            return new(0, true, "✓ Cache Microsoft Store déjà vide", "✓ Microsoft Store cache already empty");

        foreach (var entry in new DirectoryInfo(storeCache).EnumerateFileSystemInfos())
        {
            try
            {
                if (PathExpander.IsReparseLink(entry)) continue;
                tally.Recycle(entry.FullName, FolderSizing.MeasureEntry(entry));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* in use: kept */ }
        }
        var (freed, moved) = (tally.Freed, tally.Moved);
        return tally.Result(
            moved > 0 && freed > 0 ? $"✓ Cache nettoyé ({ByteFormatter.Format(freed)})"
                : moved > 0 ? "✓ Cache nettoyé" : "✓ Cache Microsoft Store déjà propre",
            moved > 0 && freed > 0 ? $"✓ Cache cleaned ({ByteFormatter.Format(freed)})"
                : moved > 0 ? "✓ Cache cleaned" : "✓ Microsoft Store cache already clean");
    }

    private static TaskOutcome RunStaleUpdatersClean(Tally tally)
    {
        // Purge's own downloads are not user data: no scope applies to them.
        tally.Freed += UpdateService.PurgeStaleInstallers(
            Path.Combine(AppData.Folder, "Updates"), UpdateService.CurrentVersion);

        foreach (var dir in PathExpander.Expand("%LOCALAPPDATA%\\*-updater\\pending"))
        {
            try
            {
                if (!Directory.Exists(dir) || DeletionSafetyPolicy.IsProtected(dir)) continue;
                var size = FolderSizing.Measure(dir).Bytes;
                if (size > 0) tally.Recycle(dir, size);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* in use: kept */ }
        }

        var freed = tally.Freed;
        return tally.Result(
            freed > 0 ? $"✓ {ByteFormatter.Format(freed)} d'installeurs nettoyés" : "✓ Aucun installeur à nettoyer",
            freed > 0 ? $"✓ {ByteFormatter.Format(freed)} of installers cleaned" : "✓ No installer to clean");
    }
}
