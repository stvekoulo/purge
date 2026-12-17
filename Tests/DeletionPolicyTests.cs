using PurgeWin.Models;
using PurgeWin.Services;

/// Exercises DeletionSafetyPolicy.Evaluate on a disposable temp tree only.
internal static class DeletionPolicyTests
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern uint GetShortPathName(string longPath, System.Text.StringBuilder shortPath, int length);

    public static void Run(Action<string, bool> check)
    {
        var root = Path.Combine(Path.GetTempPath(), "PurgePolicyTest_" + Guid.NewGuid().ToString("N"));
        var cache = Directory.CreateDirectory(Path.Combine(root, "Vendor", "Cache")).FullName;
        try
        {
            var old = DateTime.Now.AddDays(-10);
            var stale = Directory.CreateDirectory(Path.Combine(cache, "stale")).FullName;
            File.WriteAllText(Path.Combine(stale, "a.bin"), "x");
            File.SetLastWriteTime(Path.Combine(stale, "a.bin"), old);
            File.SetCreationTime(Path.Combine(stale, "a.bin"), old);
            Directory.SetLastWriteTime(stale, old);
            Directory.SetCreationTime(stale, old);
            // Extracted or copied today with an old write time: still recent.
            var copied = Directory.CreateDirectory(Path.Combine(cache, "copied")).FullName;
            File.WriteAllText(Path.Combine(copied, "b.bin"), "x");
            File.SetLastWriteTime(Path.Combine(copied, "b.bin"), old);
            Directory.SetLastWriteTime(copied, old);
            Directory.SetCreationTime(copied, old);

            var deep = Directory.CreateDirectory(Path.Combine(cache, "busy", "nested")).FullName;
            File.WriteAllText(Path.Combine(deep, "fresh.bin"), "x");
            Directory.SetLastWriteTime(deep, old);
            Directory.SetLastWriteTime(Path.GetDirectoryName(deep)!, old);

            var contents = new CatalogEntry { Mode = "contents", MinAgeHours = 24, Paths = [cache] };
            var folder = new CatalogEntry { Mode = "folder", Paths = [cache] };

            check("Contents mode allows an old child of an approved folder",
                DeletionSafetyPolicy.Evaluate(stale, contents) == DeletionDecision.Allowed);
            check("A file copied today with an old write time is too young",
                DeletionSafetyPolicy.Evaluate(copied, contents) == DeletionDecision.TooYoung);
            check("A folder with a recent file deep inside is too young",
                DeletionSafetyPolicy.Evaluate(Path.GetDirectoryName(deep)!, contents) == DeletionDecision.TooYoung);
            check("Contents mode never allows the approved folder itself",
                DeletionSafetyPolicy.Evaluate(cache, contents) == DeletionDecision.NotInAllowlist);
            check("Contents mode refuses grandchildren",
                DeletionSafetyPolicy.Evaluate(deep, contents) == DeletionDecision.NotInAllowlist);
            check("Folder mode allows exactly the approved folder",
                DeletionSafetyPolicy.Evaluate(cache, folder) == DeletionDecision.Allowed);
            check("Folder mode refuses a sibling outside the catalog",
                DeletionSafetyPolicy.Evaluate(Path.GetDirectoryName(cache)!, folder) == DeletionDecision.NotInAllowlist);
            check("Missing targets are reported, not deleted",
                DeletionSafetyPolicy.Evaluate(Path.Combine(cache, "gone"), contents) == DeletionDecision.Missing);
            var shortName = new System.Text.StringBuilder(1024);
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (GetShortPathName(windows, shortName, shortName.Capacity) > 0 && shortName.ToString().Contains('~'))
                check("An 8.3 alias of a protected folder is still protected", DeletionSafetyPolicy.IsProtected(shortName.ToString()));
            else Console.WriteLine("SKIP: 8.3 names disabled on this volume");
            check("Ambiguous trailing-dot paths are refused",
                DeletionSafetyPolicy.Evaluate(stale + ".", contents) == DeletionDecision.NotInAllowlist);
            check("Aged children skip folders changed deep inside",
                FolderSizing.AgedChildren(cache, 24).Select(c => c.FullName).SequenceEqual([stale]));

            var file = new FileInfo(Path.Combine(stale, "a.bin"));
            var stamp = new ScanStamp(file.Length, file.LastWriteTime);
            check("Scan stamp matches the untouched file", stamp.Matches(file));
            File.WriteAllText(file.FullName, "replaced");
            check("Scan stamp rejects a file replaced since the scan", !stamp.Matches(new FileInfo(file.FullName)));
            check("Recycle Bin accepts a small file on a fixed drive", RecycleBin.CannotRecycle(file.FullName, 10) is null);
            check("Recycle Bin refuses an item larger than its capacity",
                RecycleBin.CannotRecycle(file.FullName, new DriveInfo(Path.GetPathRoot(file.FullName)!).TotalSize) is not null);

            check("Catalog paths on a network share are never expanded",
                !PathExpander.Expand(@"\\server\share\Cache").Any() && !PathExpander.Expand(@"relative\Cache").Any());
            var settings = Path.Combine(root, "settings.json");
            File.WriteAllText(settings, "{ \"Language\": ");
            string? logged = null;
            var loaded = JsonFile.Read<Dictionary<string, string>>(settings, m => logged = m);
            check("Damaged settings load as defaults and are kept aside",
                loaded.Count == 0 && !File.Exists(settings) && logged != null
                && Directory.GetFiles(root, "settings.json.corrupt-*").Length == 1);

            var link = Path.Combine(cache, "link");
            try
            {
                Directory.CreateSymbolicLink(link, stale);
                check("Symbolic links inside an approved folder are refused",
                    DeletionSafetyPolicy.Evaluate(link, contents) == DeletionDecision.ReparsePoint);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine("SKIP: symbolic link test needs Developer Mode or elevation");
            }
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
