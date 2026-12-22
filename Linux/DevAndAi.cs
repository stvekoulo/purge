using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using PurgeWin.Services;

namespace Purge.Linux;

sealed record ArtifactRule(string Folder, string[] Markers, string ExplainFr, string ExplainEn);
sealed record OllamaEntry(string Manifest, string Name, string Fingerprint, string[] Exclusive, long Bytes)
{
    public IEnumerable<string> AllPaths => Exclusive.Prepend(Manifest);
}

static class DevAndAi
{
    public static readonly ArtifactRule[] Rules =
    [
        new("node_modules", ["package.json"], "Dépendances Node.js. Recréées avec npm/pnpm/yarn install.", "Node.js dependencies. Recreated with npm/pnpm/yarn install."),
        new(".next", ["package.json"], "Sortie de compilation Next.js. Recréée au prochain build.", "Next.js build output. Rebuilt on next run."),
        new(".nuxt", ["package.json"], "Sortie de compilation Nuxt. Recréée au prochain build.", "Nuxt build output. Rebuilt on next run."),
        new(".turbo", ["package.json"], "Cache local Turborepo. Recréé au prochain build.", "Local Turborepo cache. Rebuilt on next run."),
        new("dist", ["package.json"], "Sortie compilée JS/TS. Recréée avec votre script build.", "Compiled JS/TS output. Rebuilt via your build script."),
        new("target", ["Cargo.toml"], "Artefacts compilés Rust/Cargo. Recréés avec cargo build.", "Compiled Rust/Cargo artifacts. Rebuilt with cargo build."),
        new("bin", ["project.json", "*.csproj", "*.fsproj", "*.vbproj"], "Binaires compilés .NET. Recréés avec dotnet build.", "Compiled .NET binaries. Rebuilt with dotnet build."),
        new("obj", ["project.json", "*.csproj", "*.fsproj", "*.vbproj"], "Objets intermédiaires .NET. Recréés avec dotnet build.", "Intermediate .NET objects. Rebuilt with dotnet build."),
        new(".venv", ["pyproject.toml", "requirements.txt", "setup.py"], "Environnement virtuel Python. Recréé avec python -m venv / uv sync.", "Python virtual environment. Recreated with venv or uv sync."),
        new("__pycache__", ["pyproject.toml", "requirements.txt", "setup.py", "*.py"], "Bytecode Python compilé. Recréé automatiquement.", "Compiled Python bytecode. Rebuilt automatically."),
        new(".gradle", ["build.gradle", "build.gradle.kts", "settings.gradle", "settings.gradle.kts"], "Cache Gradle local du projet. Recréé au prochain build.", "Project-local Gradle cache. Rebuilt on next build."),
    ];

    public static readonly (string Fr, string En) Locked =
        ("Projet verrouillé (Git ou serveur actif) · Lecture seule", "Project locked (active Git or dev server) · Read only");

    public static ArtifactRule? MatchArtifact(string parentDir, string folderName)
    {
        foreach (var rule in Rules)
        {
            if (!string.Equals(rule.Folder, folderName, StringComparison.Ordinal)) continue;
            if (HasAnyMarker(parentDir, rule.Markers)) return rule;
        }
        return null;
    }

    static bool HasAnyMarker(string parentDir, string[] markers)
    {
        try
        {
            foreach (var marker in markers)
            {
                if (marker.StartsWith("*.", StringComparison.Ordinal))
                {
                    var ext = marker[1..];
                    if (ScanFiles.Entries(new(parentDir), default).Any(f => f is FileInfo && f.Extension.Equals(ext, StringComparison.OrdinalIgnoreCase)))
                        return true;
                }
                else
                {
                    var full = Path.Combine(parentDir, marker);
                    if (File.Exists(full) && !PathExpander.IsReparsePoint(full)) return true;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return false;
    }

    // A linked worktree's .git is a "gitdir: <admin>" file. An unreadable pointer,
    // a lock, or a merge/rebase in progress keeps the project read-only.
    public static bool HasActiveLock(string projectRoot)
    {
        if (Path.Exists(Path.Combine(projectRoot, ".next", "dev", "lock"))) return true;
        var git = Path.Combine(projectRoot, ".git");
        string? admin = Directory.Exists(git) ? git : null;
        if (admin == null && Path.Exists(git))
        {
            try
            {
                var info = new FileInfo(git);
                var line = info.LinkTarget == null && info.Length < 4096 ? File.ReadAllText(git).Trim() : "";
                if (!line.StartsWith("gitdir: ", StringComparison.Ordinal)) return true;
                admin = Path.GetFullPath(line[8..], projectRoot);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return true; }
        }
        return admin != null && new[] { "index.lock", "HEAD.lock", "locked", "MERGE_HEAD", "rebase-merge", "rebase-apply" }
            .Any(n => Path.Exists(Path.Combine(admin, n)));
    }

    public static bool CanCleanDev(string home, Item item, IReadOnlyList<string> excluded)
    {
        if (item.Page != Page.Dev || !item.Eligible || !item.IsDir || item.ProjectRoot is not { } root) return false;
        if (!Trash.IsUnder(item.Path, home) || Trash.IsExcluded(item.Path, excluded) || Trash.HasExcludedChild(item.Path, excluded)) return false;
        if (!ScanFiles.CanWalkRoot(root) || HasActiveLock(root)) return false;
        if (Path.GetDirectoryName(item.Path) is not { } parent || !string.Equals(parent, root, StringComparison.Ordinal)) return false;
        return MatchArtifact(root, Path.GetFileName(item.Path)) != null;
    }

    public static string OllamaRoot(string home, bool useEnv)
    {
        if (useEnv && Environment.GetEnvironmentVariable("OLLAMA_MODELS") is { Length: > 0 } env
            && Path.IsPathFullyQualified(env))
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(env));
        return Path.Combine(home, ".ollama", "models");
    }

    public static bool IsOllamaRunning()
    {
        try
        {
            var running = Process.GetProcessesByName("ollama");
            foreach (var p in running) p.Dispose();
            return running.Length > 0;
        }
        catch { return true; }
    }

    public static List<OllamaEntry> ReadOllama(string root, string home, IReadOnlyList<string> excluded, CancellationToken token)
    {
        var manifests = Path.Combine(root, "manifests");
        var blobs = Path.Combine(root, "blobs");
        if (!Trash.IsUnder(root, home) || Trash.IsExcluded(root, excluded) || Trash.IsExcluded(manifests, excluded)
            || !ScanFiles.CanWalkRoot(manifests) || !ScanFiles.CanWalkRoot(blobs)) return [];
        var owners = new Dictionary<string, int>(StringComparer.Ordinal);
        var entries = new List<(string File, string Name, string Hash, HashSet<string> Parts)>();
        try
        {
            var stack = new Stack<DirectoryInfo>();
            stack.Push(new DirectoryInfo(manifests));
            while (stack.TryPop(out var dir))
            {
                foreach (var entry in dir.EnumerateFileSystemInfos())
                {
                    token.ThrowIfCancellationRequested();
                    var rel = Path.GetRelativePath(manifests, entry.FullName).Split(Path.DirectorySeparatorChar);
                    if (rel.Length > 8 || PathExpander.IsReparseLink(entry)) return [];
                    if (entry is DirectoryInfo child) { stack.Push(child); continue; }
                    if (rel.Length < 3 || entries.Count >= 5000 || ((FileInfo)entry).Length > 1048576) return [];
                    using var file = new FileStream(entry.FullName, FileMode.Open, FileAccess.Read, FileShare.Read);
                    var bytes = new byte[(int)file.Length];
                    file.ReadExactly(bytes);
                    using var json = JsonDocument.Parse(bytes);
                    var doc = json.RootElement;
                    if (doc.GetProperty("schemaVersion").GetInt32() != 2) return [];
                    var parts = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var layer in doc.GetProperty("layers").EnumerateArray().Prepend(doc.GetProperty("config")))
                    {
                        var digest = layer.GetProperty("digest").GetString();
                        if (digest is not { Length: 71 } || !digest.StartsWith("sha256:", StringComparison.Ordinal)
                            || !digest[7..].All(char.IsAsciiHexDigit)) return [];
                        parts.Add(Path.Combine(blobs, "sha256-" + digest[7..]));
                    }
                    foreach (var part in parts) owners[part] = owners.GetValueOrDefault(part) + 1;
                    int start = rel.Length > 3 && rel[1] == "library" ? 2 : 1;
                    string name = string.Join("/", rel[start..^1]) + ":" + rel[^1];
                    entries.Add((entry.FullName, name, Convert.ToHexString(SHA256.HashData(bytes)), parts));
                }
            }

            var result = new List<OllamaEntry>();
            foreach (var m in entries)
            {
                token.ThrowIfCancellationRequested();
                var exclusive = m.Parts.Where(p => owners[p] == 1).Order(StringComparer.Ordinal).ToArray();
                if (exclusive.Any(p => !File.Exists(p) || PathExpander.IsReparsePoint(p) || Trash.IsExcluded(p, excluded))) continue;
                long bytes = exclusive.Sum(p => new FileInfo(p).Length) + new FileInfo(m.File).Length;
                result.Add(new(m.File, m.Name, m.Hash, exclusive, bytes));
            }
            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or JsonException or KeyNotFoundException or FormatException or OverflowException) { return []; }
    }

    public static bool MatchesOllama(OllamaEntry reviewed, IEnumerable<OllamaEntry> current) =>
        current.Any(m => m.Manifest == reviewed.Manifest && m.Fingerprint == reviewed.Fingerprint
            && m.Bytes == reviewed.Bytes && m.Exclusive.SequenceEqual(reviewed.Exclusive, StringComparer.Ordinal));

    public static IEnumerable<Item> ScanAiModels(string home, DesktopPaths paths, IReadOnlyList<string> excluded, bool useEnv, CancellationToken token)
    {
        var list = new List<Item>();
        foreach (var model in ReadOllama(OllamaRoot(home, useEnv), home, excluded, token))
        {
            if (!UnixFile.TryRead(model.Manifest, out var id)) continue;
            list.Add(new Item(Page.Large, "Ollama · " + model.Name, model.Manifest, model.Bytes,
                File.GetLastWriteTimeUtc(model.Manifest), id, Eligible: true, Kind: LargeKind.AiModel,
                Detail: "Ollama", Ollama: model));
        }
        var hfRoot = (useEnv ? Environment.GetEnvironmentVariable("HF_HUB_CACHE") : null)
            ?? Path.Combine(paths.Cache, "huggingface", "hub");
        if (Trash.IsUnder(hfRoot, home) && !Trash.IsExcluded(hfRoot, excluded) && ScanFiles.CanWalkRoot(hfRoot))
        {
            foreach (var dir in ScanFiles.Entries(new(hfRoot), token).OfType<DirectoryInfo>()
                .Where(d => d.Name.StartsWith("models--", StringComparison.Ordinal)))
            {
                if (Trash.IsExcluded(dir.FullName, excluded) || !UnixFile.TryRead(dir.FullName, out var id)) continue;
                var (bytes, mod) = FolderSizing.Measure(dir.FullName, token);
                if (bytes < 5 * 1024 * 1024) continue;
                var name = dir.Name["models--".Length..].Replace("--", "/");
                list.Add(new Item(Page.Large, "Hugging Face · " + name, dir.FullName, bytes,
                    mod.ToUniversalTime(), id, Eligible: true, IsDir: true, Kind: LargeKind.AiModel, Detail: "Hugging Face Hub"));
            }
        }
        string[] weightStores =
        [
            Path.Combine(paths.Cache, "lm-studio", "models"),
            Path.Combine(home, ".lmstudio", "models"),
            Path.Combine(paths.Data, "nomic.ai", "GPT4All"),
            Path.Combine(home, "jan", "models"),
        ];
        foreach (var store in weightStores.Where(s => Trash.IsUnder(s, home) && !Trash.IsExcluded(s, excluded) && ScanFiles.CanWalkRoot(s)))
        {
            foreach (var f in WalkFiles(store, excluded, token))
            {
                if (f.Length < 50L * 1024 * 1024 || !UnixFile.TryRead(f.FullName, out var id)) continue;
                list.Add(new Item(Page.Large, f.Name, f.FullName, f.Length, f.LastWriteTimeUtc, id,
                    Eligible: true, Kind: LargeKind.AiModel, Detail: Path.GetFileName(store)));
            }
        }
        return list;
    }

    static IEnumerable<FileInfo> WalkFiles(string root, IReadOnlyList<string> excluded, CancellationToken token)
    {
        var stack = new Stack<DirectoryInfo>();
        stack.Push(new DirectoryInfo(root));
        while (stack.TryPop(out var dir))
        {
            foreach (var e in ScanFiles.Entries(dir, token))
            {
                if (Trash.IsExcluded(e.FullName, excluded)) continue;
                if (e is DirectoryInfo sub) stack.Push(sub);
                else if (e is FileInfo file) yield return file;
            }
        }
    }
}
