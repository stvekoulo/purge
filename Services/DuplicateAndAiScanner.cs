using PurgeWin.Models;

namespace PurgeWin.Services;

/// Purge for Windows:
/// 1) Scans local AI model stores (Ollama, Hugging Face Hub, LM Studio, GPT4All, Jan)
/// 2) Groups byte-identical files (size -> first/last 8 KB -> SHA-256) and suggests a keeper.
public static class DuplicateAndAiScanner
{
    public static List<LargeFileItem> ScanAiModels(ISet<string> excluded, CancellationToken token, PathScope? scope = null)
    {
        var list = new List<LargeFileItem>();
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        foreach (var path in ChromeModels.Folders())
        {
            token.ThrowIfCancellationRequested();
            if (excluded.Contains(path) || scope?.CanDelete(path) == false || !ScanFiles.CanWalkRoot(path)) continue;
            var (bytes, modified) = FolderSizing.Measure(path, token);
            if (bytes < LargeFileScanner.MinimumBytes) continue;
            string channel = new DirectoryInfo(path).Parent!.Parent!.Name;
            list.Add(new LargeFileItem
            {
                FullPath = path, Name = $"{channel} · Gemini Nano", FolderDisplay = path,
                Category = LargeFileCategory.AiModel, Bytes = bytes, LastModified = modified,
                SpecialLabel = "Modèle local Chrome", SpecialLabelEn = "Chrome on-device model",
                SpecialExplanation = "Quittez Chrome avant le nettoyage. Le navigateur peut télécharger à nouveau ce modèle.",
                SpecialExplanationEn = "Quit Chrome before cleaning. The browser may download this model again."
            });
        }

        var hfRoot = Environment.GetEnvironmentVariable("HF_HUB_CACHE")
            ?? Path.Combine(Environment.GetEnvironmentVariable("HF_HOME") ?? Path.Combine(home, ".cache", "huggingface"), "hub");
        if (ScanFiles.CanWalkRoot(hfRoot) && (scope == null || scope.Allows(hfRoot)))
        {
            foreach (var dir in SafeDirs(hfRoot, "models--*"))
            {
                token.ThrowIfCancellationRequested();
                if (excluded.Contains(dir) || scope?.CanDelete(dir) == false) continue;
                var (bytes, mod) = FolderSizing.Measure(dir, token);
                if (bytes < LargeFileScanner.MinimumBytes) continue;
                var modelName = Path.GetFileName(dir).Replace("models--", "").Replace("--", "/");
                list.Add(new LargeFileItem
                {
                    FullPath = dir, Name = modelName, FolderDisplay = "Hugging Face Hub",
                    Bytes = bytes, LastModified = mod, Category = LargeFileCategory.AiModel,
                    SpecialLabel = "Modèle Hugging Face", SpecialLabelEn = "Hugging Face model",
                    SpecialExplanation = "Poids de modèle IA local stocké dans le cache Hugging Face Hub.",
                    SpecialExplanationEn = "Local AI model weights stored in the Hugging Face Hub cache.",
                });
            }
        }

        foreach (var model in OllamaInventory.Read(OllamaInventory.Root,
            scope ?? new PathScope(PathScope.AvailableRoots(), excluded), token))
        {
            list.Add(new LargeFileItem
            {
                FullPath = model.Manifest, Name = model.Name, FolderDisplay = "Ollama", Ollama = model,
                Bytes = model.Bytes, LastModified = File.GetLastWriteTime(model.Manifest),
                Category = LargeFileCategory.AiModel, SpecialLabel = "Ollama",
                SpecialExplanation = "Seuls le manifeste et les fichiers propres à ce modèle sont comptés. Les données partagées restent en place.",
                SpecialExplanationEn = "Only the manifest and files unique to this model are counted. Shared data stays in place."
            });
        }

        (string App, string Path)[] weightStores =
        [
            ("LM Studio", Path.Combine(home, ".lmstudio", "models")),
            ("LM Studio", Path.Combine(home, ".cache", "lm-studio", "models")),
            ("GPT4All", Path.Combine(localApp, "nomic.ai", "GPT4All")),
            ("Jan", Path.Combine(home, "jan", "models")),
            ("Jan", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Jan", "data", "models")),
        ];

        foreach (var (app, store) in weightStores.Where(s => scope?.Allows(s.Path) != false && ScanFiles.CanWalkRoot(s.Path)))
        {
            try
            {
                foreach (var f in new DirectoryInfo(store).EnumerateFiles("*", new EnumerationOptions
                {
                    RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint,
                }))
                {
                    token.ThrowIfCancellationRequested();
                    if (!ScanFiles.IsLocal(f.Attributes) || f.Length < 50L * 1024 * 1024 || excluded.Contains(f.FullName) || scope?.CanDelete(f.FullName) == false) continue;
                    list.Add(new LargeFileItem
                    {
                        FullPath = f.FullName, Name = f.Name, FolderDisplay = app,
                        Bytes = f.Length, LastModified = f.LastWriteTime, Category = LargeFileCategory.AiModel,
                        SpecialLabel = "Modèle IA local", SpecialLabelEn = "Local AI model",
                        SpecialExplanation = $"Modèle téléchargé par {app}. Quittez {app} avant le nettoyage ; il faudra le retélécharger pour l’utiliser à nouveau.",
                        SpecialExplanationEn = $"Model downloaded by {app}. Quit {app} before cleaning; you will need to download it again to use it.",
                    });
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { }
        }
        return list;
    }

    internal static List<List<LargeFileItem>> FindDuplicates(List<LargeFileItem> items, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var candidates = items.Where(i => i.Category != LargeFileCategory.AiModel)
            .DistinctBy(i => i.FullPath, StringComparer.OrdinalIgnoreCase)
            .GroupBy(i => i.Bytes)
            .Where(g => g.Count() > 1);

        var groups = new List<List<LargeFileItem>>();
        foreach (var sizeGroup in candidates)
        {
            token.ThrowIfCancellationRequested();
            var byQuick = sizeGroup.GroupBy(i => ScanFiles.Hash(i.FullPath, i.Bytes, true, token));
            foreach (var sample in byQuick.Where(g => g.Key != null && g.Count() > 1))
            {
                var byFull = sample.GroupBy(i => ScanFiles.Hash(i.FullPath, i.Bytes, false, token));
                foreach (var dupSet in byFull.Where(g => g.Key != null && g.Count() > 1))
                {
                    groups.Add(dupSet.OrderBy(i => i.FullPath.Contains("\\Downloads\\", StringComparison.OrdinalIgnoreCase))
                        .ThenBy(i => i.LastModified)
                        .ThenBy(i => i.FullPath, StringComparer.OrdinalIgnoreCase).ToList());
                }
            }
        }
        return groups;
    }

    internal static void ApplyDuplicateGroups(List<List<LargeFileItem>> groups)
    {
        int index = 0;
        foreach (var members in groups)
        {
            var id = $"dup-{++index}";
            foreach (var item in members)
            {
                item.DuplicateGroupCount = members.Count;
                item.IsDuplicateKeeper = ReferenceEquals(item, members[0]);
                item.DuplicateGroupId = id;
            }
        }
    }

    public static void NormalizeDuplicateGroups(IEnumerable<LargeFileItem> items)
    {
        foreach (var group in items.Where(i => i.IsDuplicate).GroupBy(i => i.DuplicateGroupId).ToList())
        {
            var members = group.Where(i => File.Exists(i.FullPath)).ToList();
            if (members.Count < 2)
            {
                foreach (var item in group)
                {
                    item.DuplicateGroupId = null;
                    item.IsDuplicateKeeper = false;
                    item.DuplicateGroupCount = 0;
                }
                continue;
            }
            var keeper = members.FirstOrDefault(i => i.IsDuplicateKeeper && !i.IsSelected)
                ?? members.FirstOrDefault(i => !i.IsSelected) ?? members[0];
            // If the original vanished after a failed cleanup, never keep a retry
            // selection on the newly protected copy.
            keeper.IsSelected = false;
            foreach (var item in members)
            {
                item.DuplicateGroupCount = members.Count;
                item.IsDuplicateKeeper = ReferenceEquals(item, keeper);
            }
        }
    }

    private static IEnumerable<string> SafeDirs(string root, string pattern)
    {
        try { return Directory.EnumerateDirectories(root, pattern).ToList(); }
        catch { return []; }
    }
}
