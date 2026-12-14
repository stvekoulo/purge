using System.Security.Cryptography;
using System.Text.Json;

namespace PurgeWin.Services;

internal sealed record OllamaModel(string Manifest, string Name, string Fingerprint, string[] Exclusive, long Bytes)
{
    internal IEnumerable<string> Paths => Exclusive.Prepend(Manifest);
}

internal static class OllamaInventory
{
    internal static string Root { get; } = PathScope.Normalize(Environment.GetEnvironmentVariable("OLLAMA_MODELS"))
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ollama", "models");

    internal static bool IsManaged(string path) =>
        PathScope.IsWithin(path, Path.Combine(Root, "blobs")) || PathScope.IsWithin(path, Path.Combine(Root, "manifests"));

    internal static List<OllamaModel> Read(string root, PathScope scope, CancellationToken token)
    {
        var manifests = Path.Combine(root, "manifests");
        var blobs = Path.Combine(root, "blobs");
        if (!scope.Allows(root) || !scope.CanDelete(manifests) || !ScanFiles.CanWalkRoot(manifests)
            || !ScanFiles.CanWalkRoot(blobs) || root.StartsWith(@"\\", StringComparison.Ordinal)) return [];
        var owners = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var entries = new List<(string File, string Name, string Hash, HashSet<string> Parts)>();
        try
        {
            // An incomplete inventory cannot prove that a layer is unshared.
            var stack = new Stack<DirectoryInfo>();
            stack.Push(new DirectoryInfo(manifests));
            while (stack.TryPop(out var directory))
            {
                foreach (var entry in directory.EnumerateFileSystemInfos())
                {
                    token.ThrowIfCancellationRequested();
                    var relative = Path.GetRelativePath(manifests, entry.FullName).Split(Path.DirectorySeparatorChar);
                    if (relative.Length > 8 || !ScanFiles.IsLocal(entry.Attributes)
                        || entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) return [];
                    if (entry is DirectoryInfo child) { stack.Push(child); continue; }
                    if (relative.Length < 3 || entries.Count >= 10000 || ((FileInfo)entry).Length > 1048576) return [];
                    using var file = new FileStream(entry.FullName, FileMode.Open, FileAccess.Read, FileShare.Read);
                    if (file.Length > 1048576) return [];
                    var bytes = new byte[(int)file.Length];
                    file.ReadExactly(bytes);
                    using var json = JsonDocument.Parse(bytes);
                    var doc = json.RootElement;
                    if (doc.GetProperty("schemaVersion").GetInt32() != 2) return [];
                    var parts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var layer in doc.GetProperty("layers").EnumerateArray().Prepend(doc.GetProperty("config")))
                    {
                        var digest = layer.GetProperty("digest").GetString();
                        if (digest is not { Length: 71 } || !digest.StartsWith("sha256:", StringComparison.Ordinal)
                            || !digest[7..].All(char.IsAsciiHexDigit)) return [];
                        parts.Add(Path.Combine(blobs, "sha256-" + digest[7..]));
                    }
                    foreach (var part in parts) owners[part] = owners.GetValueOrDefault(part) + 1;
                    int start = relative.Length > 3 && relative[1] == "library" ? 2 : 1;
                    string name = string.Join("/", relative[start..^1]) + ":" + relative[^1];
                    entries.Add((entry.FullName, name, Convert.ToHexString(SHA256.HashData(bytes)), parts));
                }
            }

            var result = new List<OllamaModel>();
            foreach (var model in entries)
            {
                token.ThrowIfCancellationRequested();
                var exclusive = model.Parts.Where(p => owners[p] == 1).Order(StringComparer.OrdinalIgnoreCase).ToArray();
                if (exclusive.Any(p => !scope.CanDelete(p) || !File.Exists(p)
                    || File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint) || !ScanFiles.IsLocal(File.GetAttributes(p)))) continue;
                long bytes = exclusive.Sum(p => new FileInfo(p).Length) + new FileInfo(model.File).Length;
                result.Add(new(model.File, model.Name, model.Hash, exclusive, bytes));
            }
            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or JsonException or KeyNotFoundException or FormatException or OverflowException) { return []; }
    }

    internal static bool Matches(OllamaModel reviewed, IEnumerable<OllamaModel> current) =>
        current.Any(m => m.Manifest == reviewed.Manifest && m.Fingerprint == reviewed.Fingerprint
            && m.Bytes == reviewed.Bytes && m.Exclusive.SequenceEqual(reviewed.Exclusive, StringComparer.OrdinalIgnoreCase));
}
