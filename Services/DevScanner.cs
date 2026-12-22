using PurgeWin.Models;

namespace PurgeWin.Services;

/// Purge for Windows:
/// with multi-drive support (scans C:\, D:\, E:\, etc. when selected).
public static partial class DevScanner
{
    private sealed record GlobalToolSpec(
        string Id, string TitleFr, string TitleEn, string Icon, SafetyLevel Level, string ExplainFr, string ExplainEn, string[] Paths);

    private sealed record ArtifactRule(
        string Folder, string ProjectType, string Icon, string[] RootMarkers, SafetyLevel Level, string Reinstall);

    /// What unattended cleaning may touch: any change requires a new approval.
    internal static IEnumerable<string> GlobalScope =>
        GlobalSpecs.Select(s => $"{s.Id}|{s.Level}|{string.Join(';', s.Paths)}");

    private static readonly GlobalToolSpec[] GlobalSpecs =
    [
        new("dev-unity-cache", "Cache de paquets Unity", "Unity package cache", "unity", SafetyLevel.Medium,
            "Unity téléchargera à nouveau les paquets nécessaires aux projets.",
            "Unity will download project packages again.", [@"%LOCALAPPDATA%\Unity\cache"]),
        new("dev-unity-assets", "Téléchargements Unity Asset Store", "Unity Asset Store downloads", "unity", SafetyLevel.Medium,
            "Vérifiez que les paquets restent disponibles avant de les retirer.",
            "Check the packages are still available before removal.", [@"%APPDATA%\Unity\Asset Store-5.x"]),
        new("dev-prek", "Cache prek", "prek cache", "git", SafetyLevel.Medium,
            "Les environnements de hooks devront être reconstruits.", "Hook environments will need rebuilding.",
            [@"%USERPROFILE%\.cache\prek"]),
        new("dev-npm", "Cache npm", "npm Cache", "nodedotjs", SafetyLevel.Safe,
            "Archive des paquets téléchargés par npm. Recréé automatiquement lors du prochain npm install.",
            "Downloaded package tarballs cached by npm. Rebuilt automatically on the next npm install.",
            ["%LOCALAPPDATA%\\npm-cache", "%APPDATA%\\npm-cache"]),
        new("dev-pnpm", "Store pnpm", "pnpm Store", "pnpm", SafetyLevel.Medium,
            "Store adressé par contenu de pnpm. Le nettoyer libère de l'espace mais les projets retéléchargeront leurs paquets.",
            "Content-addressed store used by pnpm. Cleaning frees space; projects will re-fetch packages when needed.",
            ["%LOCALAPPDATA%\\pnpm\\store", "%USERPROFILE%\\.local\\share\\pnpm\\store"]),
        new("dev-yarn", "Cache Yarn", "Yarn Cache", "yarn", SafetyLevel.Safe,
            "Archive globale des paquets Yarn. Les projets installés ne sont pas touchés.",
            "Global package archive cached by Yarn. Installed projects are untouched.",
            ["%LOCALAPPDATA%\\Yarn\\Cache"]),
        // Yarn Berry's global cache doubles as the offline mirror of Plug'n'Play projects.
        new("dev-yarn-berry", "Cache Yarn Berry", "Yarn Berry Cache", "yarn", SafetyLevel.Medium,
            "Cache global de Yarn 2+. Les projets Plug'n'Play hors ligne devront retélécharger leurs paquets.",
            "Global cache of Yarn 2+. Offline Plug'n'Play projects will need to download their packages again.",
            ["%USERPROFILE%\\.yarn\\berry\\cache"]),
        new("dev-bun", "Cache Bun", "Bun Cache", "bun", SafetyLevel.Safe,
            "Paquets mis en cache par le gestionnaire Bun.",
            "Packages cached by the Bun package manager.",
            ["%USERPROFILE%\\.bun\\install\\cache"]),
        new("dev-nuget-http", "Cache HTTP NuGet", "NuGet HTTP Cache", "dotnet", SafetyLevel.Safe,
            "Réponses et paquets temporaires téléchargés par NuGet / .NET SDK.",
            "Temporary HTTP responses and scratch packages downloaded by NuGet / .NET SDK.",
            ["%LOCALAPPDATA%\\NuGet\\v3-cache", "%LOCALAPPDATA%\\Temp\\NuGetScratch"]),
        new("dev-pip", "Cache pip (Python)", "pip Cache (Python)", "python", SafetyLevel.Safe,
            "Wheels et archives téléchargés par pip. Vos environnements virtuels restent intacts.",
            "Downloaded wheels and source archives cached by pip. Virtual environments stay intact.",
            ["%LOCALAPPDATA%\\pip\\Cache"]),
        new("dev-uv", "Cache uv (Python)", "uv Cache (Python)", "uv", SafetyLevel.Medium,
            "Cache de roues et d'environnements construit par uv.",
            "Wheel and environment cache managed by uv.",
            ["%LOCALAPPDATA%\\uv\\cache"]),
        new("dev-gradle", "Caches Gradle", "Gradle Caches", "gradle", SafetyLevel.Safe,
            "Artefacts et wrappers compilés par Gradle. Le prochain build retéléchargera le nécessaire.",
            "Compiled artifacts and wrappers cached by Gradle. Re-downloaded on next build.",
            ["%USERPROFILE%\\.gradle\\caches", "%USERPROFILE%\\.gradle\\wrapper\\dists"]),
        new("dev-cargo", "Cache Cargo (Rust)", "Cargo Registry Cache", "rust", SafetyLevel.Safe,
            "Crates téléchargées depuis crates.io dans ~/.cargo/registry/cache.",
            "Crates downloaded from crates.io in ~/.cargo/registry/cache.",
            ["%USERPROFILE%\\.cargo\\registry\\cache"]),
        new("dev-go", "Cache de build Go", "Go Build Cache", "go", SafetyLevel.Safe,
            "Objets compilés par Go (go-build). Reconstruits au prochain go build.",
            "Compiled build artifacts cached by Go (go-build). Rebuilt on next go build.",
            ["%LOCALAPPDATA%\\go-build"]),
        new("dev-playwright", "Navigateurs Playwright", "Playwright Browsers", "playwright", SafetyLevel.Medium,
            "Binaires Chromium, Firefox et WebKit téléchargés pour les tests Playwright.",
            "Chromium, Firefox, and WebKit browser binaries downloaded for Playwright testing.",
            ["%LOCALAPPDATA%\\ms-playwright"]),
        new("dev-vscode", "VS Code (CachedData & VSIX)", "VS Code (CachedData & VSIX)", "electron", SafetyLevel.Safe,
            "Bytecode V8 mis en cache et archives d'extensions déjà installées de Visual Studio Code.",
            "Cached V8 bytecode and already-installed extension VSIXs for Visual Studio Code.",
            ["%APPDATA%\\Code\\CachedData", "%APPDATA%\\Code\\CachedExtensionVSIXs", "%APPDATA%\\Code\\Cache", "%APPDATA%\\Code\\GPUCache"]),
        new("dev-cursor", "Cursor (CachedData & Cache)", "Cursor (CachedData & Cache)", "cursor", SafetyLevel.Safe,
            "Cache de rendu et bytecode de l'éditeur Cursor. Vos réglages et index restent intacts.",
            "Renderer cache and V8 bytecode for Cursor. Your settings and indexes remain untouched.",
            ["%APPDATA%\\Cursor\\CachedData", "%APPDATA%\\Cursor\\CachedExtensionVSIXs", "%APPDATA%\\Cursor\\Cache", "%APPDATA%\\Cursor\\GPUCache"]),
        new("dev-jetbrains", "Caches JetBrains IDEs", "JetBrains IDE Caches", "jetbrains", SafetyLevel.Safe,
            "Index et caches locaux d'IntelliJ, Rider, WebStorm ou PyCharm.",
            "Local indexes and caches for IntelliJ, Rider, WebStorm, or PyCharm.",
            ["%LOCALAPPDATA%\\JetBrains\\*\\caches", "%LOCALAPPDATA%\\JetBrains\\*\\index"]),
        new("dev-expo", "Cache Expo", "Expo cache", "expo", SafetyLevel.Medium,
            "Archives Android, modèles et schémas téléchargés par Expo CLI. Les identifiants restent en place.",
            "Android packages, templates and schemas downloaded by Expo CLI. Sign-in data stays in place.",
            ["%USERPROFILE%\\.expo\\android-apk-cache", "%USERPROFILE%\\.expo\\native-modules-cache",
             "%USERPROFILE%\\.expo\\schema-cache", "%USERPROFILE%\\.expo\\template-cache", "%USERPROFILE%\\.expo\\versions-cache"]),
        new("dev-puppeteer", "Navigateurs Puppeteer", "Puppeteer browsers", "puppeteer", SafetyLevel.Medium,
            "Fermez les tests en cours. Puppeteer devra télécharger les navigateurs à nouveau.",
            "Stop running tests first. Puppeteer will need to download these browsers again.",
            ["%USERPROFILE%\\.cache\\puppeteer"]),
        new("dev-pub", "Cache Dart Pub", "Dart Pub cache", "flutter", SafetyLevel.Medium,
            "Paquets téléchargés pour Dart et Flutter. Relancez dart pub get dans les projets concernés.",
            "Packages downloaded for Dart and Flutter. Run dart pub get again in affected projects.",
            ["%LOCALAPPDATA%\\Pub\\Cache\\hosted"]),
        new("dev-pyenv-downloads", "Téléchargements pyenv", "pyenv downloads", "python", SafetyLevel.Medium,
            "Installateurs Python conservés par pyenv-win. Les versions installées restent en place.",
            "Python installers cached by pyenv-win. Installed versions stay in place.",
            ["%USERPROFILE%\\.pyenv\\pyenv-win\\install_cache"]),
        new("dev-firebase", "Émulateurs Firebase", "Firebase emulators", "firebase", SafetyLevel.Medium,
            "Fermez les émulateurs avant le nettoyage. Firebase CLI téléchargera les binaires manquants.",
            "Close the emulators before cleaning. Firebase CLI will download missing binaries.",
            ["%USERPROFILE%\\.cache\\firebase\\emulators"]),
        new("dev-composer", "Cache Composer (PHP)", "Composer Cache (PHP)", "composer", SafetyLevel.Safe,
            "Archives de paquets PHP mises en cache par Composer.",
            "PHP package archives cached by Composer.",
            ["%LOCALAPPDATA%\\Composer\\cache"]),
    ];

    private static readonly ArtifactRule[] ProjectRules =
    [
        new("node_modules", "Node.js", "nodedotjs", ["package.json"], SafetyLevel.Safe, "npm install / pnpm install / yarn"),
        new(".next", "Next.js", "nextdotjs", ["package.json"], SafetyLevel.Safe, "npm run build"),
        new(".nuxt", "Nuxt", "nodedotjs", ["nuxt.config.ts", "nuxt.config.js"], SafetyLevel.Safe, "npm run build"),
        new(".svelte-kit", "SvelteKit", "nodedotjs", ["package.json"], SafetyLevel.Safe, "npm run build"),
        new(".astro", "Astro", "nodedotjs", ["package.json"], SafetyLevel.Safe, "npm run build"),
        new(".turbo", "Turborepo", "turbo", ["package.json"], SafetyLevel.Safe, "npx turbo build"),
        new(@"node_modules\.cache\turbo", "Turborepo", "turbo", ["package.json"], SafetyLevel.Medium, "npx turbo build"),
        new(@".angular\cache", "Angular", "angular", ["angular.json"], SafetyLevel.Medium, "ng build"),
        new(".parcel-cache", "Parcel", "nodedotjs", ["package.json"], SafetyLevel.Medium, "npm run build"),
        new("target", "Rust", "rust", ["Cargo.toml"], SafetyLevel.Safe, "cargo build"),
        new(".venv", "Python venv", "python", ["pyproject.toml", "requirements.txt"], SafetyLevel.Medium, "uv venv / python -m venv .venv"),
        new("venv", "Python venv", "python", ["pyproject.toml", "requirements.txt"], SafetyLevel.Medium, "python -m venv venv"),
        new(".pytest_cache", "Pytest", "python", ["pyproject.toml", "requirements.txt"], SafetyLevel.Safe, "pytest"),
        new(".gradle", "Gradle", "gradle", ["build.gradle", "build.gradle.kts"], SafetyLevel.Safe, "gradlew build"),
    ];

    public static async Task<List<DevItem>> ScanAsync(
        Action<DevItem>? onItem, ISet<string> excluded, int staleDays,
        IReadOnlyList<string> customRoots, IReadOnlyList<string> activeDrives, CancellationToken token,
        bool globalCachesOnly = false)
    {
        var list = new List<DevItem>();
        var scope = new PathScope(activeDrives, excluded);
        await Task.Run(() =>
        {
            bool OnActiveDrive(string p) =>
                scope.CanDelete(p);

            void Emit(DevItem item)
            {
                if (!item.Paths.All(OnActiveDrive)) return;
                lock (list) list.Add(item);
                onItem?.Invoke(item);
            }

            foreach (var spec in GlobalSpecs)
            {
                token.ThrowIfCancellationRequested();
                var paths = spec.Paths.SelectMany(PathExpander.Expand)
                    .Where(p => OnActiveDrive(p) && !excluded.Contains(p) && !DeletionSafetyPolicy.IsProtected(p))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (paths.Count == 0) continue;
                long bytes = 0;
                var newest = DateTime.MinValue;
                foreach (var p in paths)
                {
                    var (b, m) = FolderSizing.Measure(p, token);
                    bytes += b;
                    if (m > newest) newest = m;
                }
                if (bytes < 64 * 1024) continue;
                Emit(new DevItem
                {
                    Id = spec.Id, Title = spec.TitleFr, TitleEn = spec.TitleEn, Subtitle = paths[0],
                    Explanation = spec.ExplainFr, ExplanationEn = spec.ExplainEn,
                    Paths = paths, Bytes = bytes, LastModified = newest, Level = spec.Level,
                    Section = DevSectionKind.GlobalCache, Icon = spec.Icon,
                });
            }

            if (!globalCachesOnly)
            {
                ScanAndroidAvds(Emit, token, scope);
                ScanToolVersions(Emit, scope, token);
                var worktreeRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                ScanProjects(Emit, staleDays, customRoots, scope, worktreeRoots, token);
                ScanAgentWorktrees(Emit, worktreeRoots, token, scope);
            }
        }, token);
        return list.OrderByDescending(i => i.Bytes).ToList();
    }

    private static void ScanAndroidAvds(Action<DevItem> emit, CancellationToken token, PathScope scope)
    {
        var avdRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".android", "avd");
        if (!scope.Allows(avdRoot) || !ScanFiles.CanWalkRoot(avdRoot)) return;
        foreach (var candidate in ScanFiles.Entries(new DirectoryInfo(avdRoot), token).OfType<DirectoryInfo>())
        {
            if (!candidate.Extension.Equals(".avd", StringComparison.OrdinalIgnoreCase)) continue;
            var dir = candidate.FullName;
            var emulatorLock = Path.Combine(dir, "hardware-qemu.ini.lock");
            if (!scope.CanDelete(dir) || File.Exists(emulatorLock) || Directory.Exists(emulatorLock)) continue;
            var (bytes, mod) = FolderSizing.Measure(dir, token);
            if (bytes < 1024 * 1024) continue;
            var name = Path.GetFileNameWithoutExtension(dir).Replace('_', ' ');
            var ini = Path.Combine(avdRoot, Path.GetFileNameWithoutExtension(dir) + ".ini");
            var paths = File.Exists(ini) && scope.CanDelete(ini) && !PathExpander.IsReparsePoint(ini) ? new List<string> { dir, ini } : new List<string> { dir };
            emit(new DevItem
            {
                Id = $"avd:{dir}", Title = $"Émulateur Android : {name}", TitleEn = $"Android emulator: {name}", Subtitle = dir,
                Explanation = "Image système et données de l'émulateur Android. À vérifier avant suppression.",
                ExplanationEn = "Android Emulator system image and userdata. Check before removing.",
                Paths = paths, Bytes = bytes, LastModified = mod, Level = SafetyLevel.Medium,
                Section = DevSectionKind.AndroidAvd, Icon = "android",
            });
        }
    }

}
