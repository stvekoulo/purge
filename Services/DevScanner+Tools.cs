using PurgeWin.Models;

namespace PurgeWin.Services;

public static partial class DevScanner
{
    private static void ScanAgentWorktrees(Action<DevItem> emit, HashSet<string> roots,
        CancellationToken token, PathScope scope)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] homeRoots = [@".cursor\worktrees", @".codex\worktrees", @".claude\worktrees",
            @"conductor\workspaces", @".t3\worktrees", @".grok\worktrees"];
        foreach (string name in homeRoots) roots.Add(Path.Combine(home, name));
        var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
        {
            if (!scope.Allows(root) || !ScanFiles.CanWalkRoot(root)) continue;
            Visit(new DirectoryInfo(root), 2);
        }

        void Visit(DirectoryInfo parent, int remaining)
        {
            foreach (var folder in ScanFiles.Entries(parent, token, FileAttributes.System).OfType<DirectoryInfo>())
            {
                var path = folder.FullName;
                if (!scope.Allows(path)) continue;
                var marker = Path.Combine(path, ".git");
                if (!File.Exists(marker))
                {
                    if (remaining > 1 && !Directory.Exists(marker)) Visit(folder, remaining - 1);
                    continue;
                }
                if (!scope.CanDelete(path) || PathExpander.IsReparsePoint(marker) || !listed.Add(path)
                    || PathScope.IsWithin(AppContext.BaseDirectory, path) || DeletionSafetyPolicy.IsProtected(path)) continue;
                var (bytes, mod) = FolderSizing.Measure(path, token);
                if (bytes < 512 * 1024) continue;
                token.ThrowIfCancellationRequested();
                var state = GitWorktreeInspector.Inspect(path, scope, token);
                var (fr, en) = state switch
                {
                    GitWorktreeState.Dirty => ("Des modifications ou des fichiers non suivis restent dans ce dossier.",
                        "This folder contains changes or untracked files."),
                    GitWorktreeState.Registered => ("Git rattache encore ce dossier au dépôt. Gérez-le depuis Git.",
                        "Git still lists this checkout. Manage it through Git."),
                    GitWorktreeState.Locked => ("Un verrou ou une opération Git empêche le nettoyage de ce dossier.",
                        "A lock or a Git operation prevents cleanup of this folder."),
                    GitWorktreeState.Clean => ("Copie détachée du dépôt. Vérifiez les fichiers ignorés par Git avant de nettoyer.",
                        "Unregistered copy. Review files ignored by Git before cleaning."),
                    _ => ("Impossible de vérifier le dépôt et ses modifications. Le dossier reste protégé.",
                        "The repository or its changes could not be verified. This folder remains protected.")
                };
                emit(new DevItem
                {
                    Id = $"wt:{path}", Title = $"Worktree · {parent.Name} / {folder.Name}", Subtitle = path,
                    Explanation = fr, ExplanationEn = en,
                    Paths = [path], Bytes = bytes, LastModified = mod, Level = SafetyLevel.Medium,
                    Section = DevSectionKind.OrphanWorktree, Icon = "git", GitState = state
                });
            }
        }
    }

    // Multiple versions can be required by different projects. Keep these
    // informational until pins, active tools and uninstallers can be verified.
    private static void ScanToolVersions(Action<DevItem> emit, PathScope scope, CancellationToken token)
    {
        var sdk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk");
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Inspect(string? root, string name, string icon, string marker, string prefix = "")
        {
            if (PathScope.Normalize(root) is not { } path || !scope.Allows(path) || !roots.Add(path)
                || !ScanFiles.CanWalkRoot(path)) return;
            var versions = ScanFiles.Entries(new DirectoryInfo(path), token).OfType<DirectoryInfo>()
                .Where(d => scope.CanDelete(d.FullName) && d.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    && Version.TryParse(d.Name[prefix.Length..], out _) && File.Exists(Path.Combine(d.FullName, marker)))
                .OrderByDescending(d => Version.Parse(d.Name[prefix.Length..])).ToList();
            foreach (var version in versions.Skip(1))
            {
                var (bytes, mod) = FolderSizing.Measure(version.FullName, token);
                if (bytes == 0) continue;
                emit(new DevItem
                {
                    Id = $"version:{version.FullName}", Title = $"{name} {version.Name}", Subtitle = version.FullName,
                    Explanation = $"La version {versions[0].Name} est aussi installée. Un projet peut encore exiger cette version.",
                    ExplanationEn = $"Version {versions[0].Name} is also installed. A project may still require this version.",
                    Paths = [version.FullName], Bytes = bytes, LastModified = mod, Level = SafetyLevel.Medium,
                    Section = DevSectionKind.ToolVersion, Icon = icon
                });
            }
        }

        Inspect(Environment.GetEnvironmentVariable("NVM_HOME"), "Node.js (nvm)", "nodedotjs", "node.exe", "v");
        Inspect(Path.Combine(home, ".pyenv", "pyenv-win", "versions"), "Python (pyenv)", "python", "python.exe");
        foreach (var location in new[] { sdk, Environment.GetEnvironmentVariable("ANDROID_HOME"),
                     Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT") })
        {
            if (PathScope.Normalize(location) is not { } root) continue;
            Inspect(Path.Combine(root, "ndk"), "Android NDK", "android", "source.properties");
            Inspect(Path.Combine(root, "build-tools"), "Android Build Tools", "android", "aapt.exe");
        }
    }
}
