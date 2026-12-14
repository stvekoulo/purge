using PurgeWin.Services;

internal static class ScannerTests
{
    internal static void Run(Action<string, bool> check)
    {
        var folder = Directory.CreateTempSubdirectory("PurgeScan-");
        try
        {
            var a = Path.Combine(folder.FullName, "a");
            var b = Path.Combine(folder.CreateSubdirectory("nested").FullName, "b");
            byte[] bytes = new byte[32768];
            File.WriteAllBytes(a, bytes);
            bytes[16384] = 1;
            File.WriteAllBytes(b, bytes);
            File.SetAttributes(b, FileAttributes.Hidden);
            check("Folder sizing includes hidden build artifacts", FolderSizing.Measure(folder.FullName).Bytes == 65536);
            string? Hash(string path, bool sample) => ScanFiles.Hash(path, bytes.Length, sample, default);
            check("Matching samples cannot establish duplicate status", Hash(a, true) is { } sample &&
                sample == Hash(b, true) && Hash(a, false) is { } full && Hash(b, false) is { } other && full != other);
            check("A stale size is rejected before hashing", ScanFiles.Hash(a, 1, false, default) is null);
            check("Cloud placeholders are excluded while sparse local files remain eligible",
                !ScanFiles.IsLocal(FileAttributes.Offline) && !ScanFiles.IsLocal((FileAttributes)0x40000)
                && !ScanFiles.IsLocal((FileAttributes)0x400000) && ScanFiles.IsLocal(FileAttributes.SparseFile));
            var checkout = folder.CreateSubdirectory("checkout");
            var marker = Path.Combine(checkout.FullName, ".git");
            File.WriteAllText(marker, "not a worktree");
            check("Malformed worktree marker is protected",
                GitWorktreeInspector.Inspect(checkout.FullName) == GitWorktreeState.Unknown);
            var admin = folder.CreateSubdirectory(Path.Combine("repo", ".git", "worktrees", "sample"));
            File.WriteAllText(marker, "gitdir: " + admin.FullName);
            File.WriteAllText(Path.Combine(admin.FullName, "index.lock"), "");
            check("Active worktree index lock is protected",
                GitWorktreeInspector.Inspect(checkout.FullName) == GitWorktreeState.Locked);
            var target = folder.CreateSubdirectory("destination").FullName;
            var source = new LargeFileMover.Source(a, bytes.Length, File.GetLastWriteTime(a));
            var scope = new PathScope([folder.FullName]);
            check("Moving within one volume is refused", !LargeFileMover.Allowed(a, target, scope, []));
            var first = LargeFileMover.CopyUnique(source, target);
            File.WriteAllText(first, "existing");
            var second = LargeFileMover.CopyUnique(source, target);
            check("Move preserves existing names and verifies the copy",
                File.ReadAllText(first) == "existing" && DuplicateFileVerifier.AreIdentical(a, second));
            try { LargeFileMover.CopyUnique(source with { Length = 1 }, target); check("Changed move source", false); }
            catch (IOException) { check("Changed move source", File.Exists(a)); }
            var manifests = folder.CreateSubdirectory("manifests/registry/library/sample");
            var blobs = folder.CreateSubdirectory("blobs");
            string Digest(char c) => "sha256:" + new string(c, 64);
            foreach (var key in "abc")
                File.WriteAllBytes(Path.Combine(blobs.FullName, Digest(key).Replace(':', '-')), [1, 2, 3]);
            void AddManifest(string tag, char layer) => File.WriteAllText(Path.Combine(manifests.FullName, tag),
                System.Text.Json.JsonSerializer.Serialize(new { schemaVersion = 2, config = new { digest = Digest('a') },
                    layers = new[] { new { digest = Digest(layer) } } }));
            AddManifest("latest", 'b');
            AddManifest("old", 'c');
            var inventory = OllamaInventory.Read(folder.FullName, scope, default);
            check("Ollama excludes shared config and counts distinct layers", inventory.Count == 2
                && inventory.All(m => m.Exclusive.Length == 1 && m.Bytes == new FileInfo(m.Manifest).Length + 3));
            AddManifest("alias", 'b');
            var updated = OllamaInventory.Read(folder.FullName, scope, default);
            check("Newly shared layer invalidates review", inventory.Any(m => m.Name == "sample:latest"
                && !OllamaInventory.Matches(m, updated)));
            File.WriteAllText(Path.Combine(manifests.FullName, "bad"), "{}");
            check("Malformed manifest prevents unsafe cleanup", OllamaInventory.Read(folder.FullName, scope, default).Count == 0);
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            try { ScanFiles.Hash(a, bytes.Length, false, cancellation.Token); check("Hash cancellation", false); }
            catch (OperationCanceledException) { check("Hash cancellation", true); }
            try { FolderSizing.MeasureEntry(folder, cancellation.Token); check("Cache sizing cancellation", false); }
            catch (OperationCanceledException) { check("Cache sizing cancellation", true); }
        }
        finally { folder.Delete(true); }
    }
}
