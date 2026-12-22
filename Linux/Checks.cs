using System.Security.Cryptography;
using PurgeWin.Services;

namespace Purge.Linux;

static class Checks
{
    public static int Run()
    {
        var root = Directory.CreateTempSubdirectory("purge-linux-").FullName;
        try
        {
            void Check(bool ok, string message)
            {
                if (!ok) throw new Exception(message);
                Console.WriteLine("PASS " + message);
            }
            string FileAt(string name, string content)
            {
                string path = Path.Combine(root, name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, content);
                return path;
            }
            string a = FileAt("Téléchargements/A", "hello");
            string b = FileAt("Téléchargements/B", "hello");
            FileAt("Téléchargements/C", "world");
            FileAt("Projet/package.json", "{}");
            FileAt("Projet/node_modules/mod/a.js", "module");
            FileAt(".config/autostart/test.desktop", "[Desktop Entry]\nName=Test");
            FileAt(".local/share/applications/test.desktop", "[Desktop Entry]\nName=Local\nName[fr]=Application Locale\nIcon=demo");
            FileAt(".local/share/Trash/files/trashed.bin", "1234567890");
            foreach (var path in new[] { ".cache/thumbnails/a", ".var/app/test/cache/a", "snap/firefox/common/.cache/a" })
                File.SetLastWriteTimeUtc(FileAt(path, "old data"), DateTime.UtcNow.AddDays(-12));
            FileAt(".cache/thumbnails/recent", "new");
            FileAt(".ssh/key", "never");
            if (OperatingSystem.IsLinux()) File.CreateSymbolicLink(Path.Combine(root, "linked"), a);

            Inventory Scan(CancellationToken t = default, IReadOnlyList<string>? excl = null, bool fr = true) =>
                new Scanner(root, 1, 7, false, excluded: excl, french: fr).Run(t);

            var inv = Scan();
            var rows = inv.Rows;
            var start = rows.Single(x => x.Page == Page.Startup);
            var config = Path.Combine(root, ".config");
            Autostart.Change(config, start);
            var paused = Scan().Rows.Single(x => x.Page == Page.Startup);
            Check(paused.Disabled, "user autostart disabled");
            Autostart.Change(config, paused);
            Check(!Scan().Rows.Single(x => x.Page == Page.Startup).Disabled, "user autostart enabled");
            var system = FileAt(".test/etc/autostart/global.desktop", "[Desktop Entry]\nName=Global\nExec=test");
            var global = new Item(Page.Startup, "Global", system, 0, File.GetLastWriteTimeUtc(system));
            var local = Autostart.Change(config, global);
            Check(File.Exists(local) && !Autostart.Disabled(File.ReadLines(system)), "system launcher left intact");
            Autostart.Change(config, global with { Path = local, Modified = File.GetLastWriteTimeUtc(local), Disabled = true });
            Check(!File.Exists(local) && File.Exists(system), "override restored");
            Check(Scan().Folders[Path.Combine(root, "Projet")] == 8, "folder map totals");
            Check(!Scanner.ScopeAllowed(root, Path.Combine(root, ".ssh")), "hidden scope refused");
            Check(Trash.IsVault(root, Path.Combine(root, ".ssh", "key")) && Trash.IsVault(root, Path.Combine(root, ".config"))
                && !Trash.IsVault(root, Path.Combine(root, "Projet")), "credential vaults never trashed");
            var partial = new Scanner(root, 1, 7, false, Path.Combine(root, "Téléchargements")).Run(default);
            Check(partial.Rows.All(x => x.Page is not (Page.Cache or Page.Dev)), "focused scan");
            var copy = rows.Single(x => x.Page == Page.Duplicates);
            Check(Trash.Valid(root, copy), "identical pair");
            Check(rows.Any(x => x.Path == copy.Keeper && !x.Eligible), "keeper protected");
            Check(rows.Count(x => x.Page == Page.Cache) == 3 && rows.Count(x => x.Page == Page.Cache && x.Eligible) == 1, "age, Snap and Flatpak");
            Check(LinuxCatalog.Caches.Length >= 30 && rows.Any(x => x.Page == Page.Cache && x.Title == "Miniatures du bureau" && !string.IsNullOrEmpty(x.Detail)), "localized cache catalog");
            Check(Scan(fr: false).Rows.Any(x => x.Page == Page.Cache && x.Title == "Desktop thumbnails"), "english cache catalog");
            Check(inv.TrashBytes == 10 && inv.TrashCount == 1, "xdg trash sizing");
            Check(rows.Any(x => x.Page == Page.Apps && x.Title == "Application Locale"), "localized desktop entry");

            // Dev cleanup + active lock + exclusions
            var devItem = rows.Single(x => x.Page == Page.Dev);
            Check(devItem.Size == 6 && devItem.Eligible && Trash.Valid(root, devItem), "dev artifact cleanable");
            Check(!Trash.Valid(root, devItem, [Path.Combine(root, "Projet", "node_modules", "mod")]), "excluded child blocks parent dev cleanup");
            Check(!Scan(excl: [Path.Combine(root, "Projet")]).Rows.Any(x => x.Page == Page.Dev), "excluded folder skipped during scan");
            var lockPath = FileAt("Projet/.git/index.lock", "busy");
            Check(!Trash.Valid(root, devItem), "active git lock blocks approved dev cleanup");
            Check(!Scan().Rows.Single(x => x.Page == Page.Dev).Eligible, "locked project scanned read-only");
            File.Delete(lockPath);

            // Swap duplicate keeper
            var swapInv = Scan();
            var dupBefore = swapInv.Rows.Single(x => x.Page == Page.Duplicates);
            string oldKeeper = dupBefore.Keeper!;
            Check(swapInv.SwapKeeper(dupBefore), "swap duplicate keeper");
            var dupAfter = swapInv.Rows.Single(x => x.Page == Page.Duplicates);
            Check(dupAfter.Path == oldKeeper && dupAfter.Keeper == dupBefore.Path
                && swapInv.Rows.Any(x => x.Page == Page.Large && x.Path == dupBefore.Path && !x.Eligible), "swapped keeper is protected");

            // Verified move without overwrite
            var dest = Directory.CreateDirectory(Path.Combine(root, "Export")).FullName;
            var first = LinuxMover.CopyUnique(a, dest);
            File.WriteAllText(first, "existing");
            var second = LinuxMover.CopyUnique(a, dest);
            Check(File.ReadAllText(first) == "existing" && DuplicateFileVerifier.AreIdentical(a, second), "verified move preserves collisions");
            Check(Directory.GetFiles(dest, ".purge-*").Length == 0, "no partial copy left behind");
            Directory.Delete(dest, true);

            // Ollama manifest & shared layer protection
            var sharedBytes = "shared-config"u8.ToArray();
            var layer1Bytes = "model-1-weights"u8.ToArray();
            var layer2Bytes = "model-2-weights"u8.ToArray();
            string Hex(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
            string sharedHex = Hex(sharedBytes), l1Hex = Hex(layer1Bytes), l2Hex = Hex(layer2Bytes);
            Directory.CreateDirectory(Path.Combine(root, ".ollama", "models", "blobs"));
            File.WriteAllBytes(Path.Combine(root, ".ollama", "models", "blobs", "sha256-" + sharedHex), sharedBytes);
            File.WriteAllBytes(Path.Combine(root, ".ollama", "models", "blobs", "sha256-" + l1Hex), layer1Bytes);
            File.WriteAllBytes(Path.Combine(root, ".ollama", "models", "blobs", "sha256-" + l2Hex), layer2Bytes);
            string ManifestJson(string layerHex) => $$"""{"schemaVersion":2,"config":{"digest":"sha256:{{sharedHex}}"},"layers":[{"digest":"sha256:{{layerHex}}"}]}""";
            FileAt(".ollama/models/manifests/registry.ollama.ai/library/alpha/latest", ManifestJson(l1Hex));
            FileAt(".ollama/models/manifests/registry.ollama.ai/library/beta/latest", ManifestJson(l2Hex));
            var ollamaModels = DevAndAi.ReadOllama(Path.Combine(root, ".ollama", "models"), root, [], default);
            Check(ollamaModels.Count == 2 && ollamaModels.All(m => m.Exclusive.Length == 1 && !m.Exclusive.Any(p => p.Contains(sharedHex))), "ollama protects shared blobs");

            // GitHub update parser
            Check(LinuxUpdater.CurrentVersion == "0.1.0-preview.5", "linux version comes from assembly");
            Check(LinuxUpdater.DistroPackageExt("Fedora Linux 41") == ".rpm"
                && LinuxUpdater.DistroPackageExt("Ubuntu 24.04 LTS") == ".deb"
                && LinuxUpdater.DistroPackageExt("Arch Linux") == ".tar.gz", "distro package preference");
            var sampleJson = """{"html_url":"https://github.com/stvekoulo/purge/releases/tag/v1.0.17","assets":[{"name":"Purge-0.1.0-preview.5-linux-x64.deb","browser_download_url":"https://github.com/stvekoulo/purge/releases/download/v1.0.17/Purge-0.1.0-preview.5-linux-x64.deb","digest":"sha256:abc"}]}""";
            Check(LinuxUpdater.CompareLinuxVersions("0.1.0-preview.10", "0.1.0-preview.3") > 0
                && LinuxUpdater.CompareLinuxVersions("0.1.0-preview.3", "0.1.0") < 0
                && LinuxUpdater.CompareLinuxVersions("0.1.0-preview.3.1", "0.1.0-preview.3") > 0
                && LinuxUpdater.CompareLinuxVersions("0.1.0-preview.3", "v0.1.0-preview.3") == 0, "semver prerelease order");
            var parsed = LinuxUpdater.ParseRelease(sampleJson, "0.1.0-preview.3", "x64", ".deb");
            Check(parsed?.Version == "0.1.0-preview.5" && parsed.AssetName == "Purge-0.1.0-preview.5-linux-x64.deb", "update parser picks newer matching asset");
            Check(LinuxUpdater.ParseRelease(sampleJson.Replace(".deb", ".AppImage"), "0.1.0-preview.3", "x64", ".AppImage")?.AssetName
                == "Purge-0.1.0-preview.5-linux-x64.AppImage", "AppImage is offered its own format");
            var sameVer = LinuxUpdater.ParseRelease(sampleJson, "0.1.0-preview.5", "x64", ".deb");
            Check(sameVer != null && sameVer.AssetUrl == null, "same version is not offered as update");

            Check(rows.Count(x => x.Page is Page.Apps or Page.Startup) == 2, "desktop entries");
            Check(!rows.Any(x => x.Title is "key" or "linked"), "private paths and symlinks");
            Check(!Trash.Valid(root + "-other", copy), "scope");
            File.WriteAllText(copy.Keeper!, "other");
            Check(!Trash.Valid(root, copy), "changed keeper");
            Check(!Scan().Rows.Any(x => x.Page == Page.Duplicates), "same size distinct contents");
            try { Scan(new CancellationToken(true)); throw new Exception("cancellation"); }
            catch (OperationCanceledException) { Check(true, "cancellation"); }
            PortChecks.Run(root, Check);
            if (OperatingSystem.IsLinux() && Environment.GetEnvironmentVariable("PURGE_TEST_TRASH") == "1")
            {
                var target = FileAt("trash-" + Guid.NewGuid() + ".txt", "temporary data");
                var candidate = Scan().Rows.Single(x => x.Path == target);
                Check(Trash.Move(root, candidate).GetAwaiter().GetResult() && !File.Exists(target), "GIO move synthetic file");
            }
            return 0;
        }
        finally { Directory.Delete(root, true); }
    }
}
