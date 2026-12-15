#if PURGE_UX_TEST
using Microsoft.UI.Xaml;
using PurgeWin.Models;
using PurgeWin.Services;
using PurgeWin.ViewModels;

namespace PurgeWin.Views;

internal static partial class ScopeIntegrationProbe
{
    private static async Task CaptureFixtureAsync(Window window, PurgeStore store, Dictionary<string, bool> results,
        DevItem build, DevItem otherBuild, OneDriveFileItem pinned)
    {
        store.ClearLargeSelection();
        store.SetAppearance("dark");
        store.SetLanguage("fr");
        store.CacheItems.Add(new CacheItem { Entry = new CatalogEntry { Key = "fixture", DisplayNameFr = "Exemple", Tag = "safe" },
            Paths = [], Bytes = 4L << 30, LastModified = DateTime.Today });
        results["Missing cache path is displayable"] = store.CacheItems[0].PathSummary.Length > 0;
        store.CacheItems.Clear();
        store.CacheItems.Add(new CacheItem { Entry = new CatalogEntry { Key = "fixture", DisplayNameFr = "Google Chrome",
            ExplanationFr = "Images et scripts conservés pour accélérer le chargement des pages.", Icon = "googlechrome", Tag = "safe" },
            Paths = [Path.Combine(AppData.Folder, "Cache")], Bytes = 4L << 30, LastModified = DateTime.Today });
        foreach (var (title, description, gb, level) in new[] {
            ("npm", "Archives de paquets réutilisées lors des installations.", 3, SafetyLevel.Safe),
            ("Gradle", "Les dépendances seront téléchargées lors de la prochaine compilation.", 5, SafetyLevel.Medium),
            ("NuGet", "Paquets .NET conservés localement.", 2, SafetyLevel.Medium) })
            store.DevItems.Add(new DevItem { Title = title, Subtitle = title, Id = title, Icon = title == "npm" ? "nodedotjs" : title.ToLowerInvariant(), Level = level, Paths = [],
                Explanation = description, Bytes = (long)gb << 30, LastModified = DateTime.Today, Section = DevSectionKind.GlobalCache });
        store.DevItems.Add(build);
        store.DevItems.Add(otherBuild);
        store.InstalledApps.Add(new InstalledAppItem { Key = "test", DisplayName = "Studio", Publisher = "Test",
            DisplayVersion = "1", AppBytes = 46L << 30, Leftovers = [], CanUninstall = false });
        store.OrphanLeftovers.Add(new OrphanLeftoverItem { FolderName = "Exemple", FullPath = Path.Combine(AppData.Folder, "exemple"),
            LocationKind = "Local", Bytes = 3L << 30, LastModified = DateTime.Today });
        var folder = new AppLeftoverItem { Path = Path.Combine(AppData.Folder, "sample", "Local"), Bytes = 1024, ScopeLabel = "Local", IsExactMatch = true };
        var owner = new InstalledAppItem { Key = "fixture-owner", DisplayName = "Test", DisplayVersion = "1", Publisher = "Fixture",
            AppBytes = 1024, Leftovers = [folder] };
        store.InstalledApps.Add(owner);
        results["Exact leftover may be reviewed"] = store.CanReviewLeftover(owner, folder);
        store.InstalledApps.First().Leftovers.Add(folder);
        results["Shared leftover kept"] = !store.CanReviewLeftover(owner, folder);
        store.InstalledApps.First().Leftovers.Clear();
        store.InstalledApps.Remove(owner);
        store.CachePhase = store.DevPhase = store.UninstallPhase = ScanPhase.Done;
        store.RefreshAllFilteredViews();
        store.DevSafety = SafetyFilter.CheckFirst;
        store.ApplyDevFilter();
        results["Dev review filter"] = store.FilteredDevItems.Count == 3 && store.FilteredDevItems.All(i => !i.IsSafe);
        store.DevSafety = SafetyFilter.All;
        store.ApplyDevFilter();
        store.DiskTotal = 512L << 30;
        store.DiskFree = 190L << 30;
        store.LastScan = DateTime.Now;
        store.OneDriveItems.Add(pinned);
        store.OneDrivePhase = store.OptimizationPhase = ScanPhase.Done;
        store.StartupItems.Add(new StartupAppItem { Id = "test", ValueName = "fixture", DisplayName = "Studio",
            Publisher = "Exemple", Command = "Studio", SourceKind = StartupSourceKind.CurrentUserRun, CanToggle = false });
        var recapYear = DateTime.Now.Month == 1 ? DateTime.Now.Year - 1 : DateTime.Now.Year;
        for (int i = 1; i <= 10; i++)
            store.History.Entries.Add(new HistoryEntry { Date = new DateTime(recapYear, i, 1), ItemCount = 8,
                FreedBytes = 500_000_000, Trigger = "safe" });
        results["Annual recap season and threshold"] = YearRecap.PromotedYear(store.History, new DateTime(recapYear, 12, 1)) == recapYear
            && YearRecap.PromotedYear(store.History, new DateTime(recapYear + 1, 1, 31)) == recapYear
            && YearRecap.PromotedYear(store.History, new DateTime(recapYear + 1, 2, 1)) == null;
        store.SetLanguage("en");
        store.SetLanguage("fr");
        if (Environment.GetEnvironmentVariable("PURGE_TEST_DATA_ROOT") != AppData.Folder
            || File.Exists(Path.Combine(AppData.Folder, "history.json")))
            throw new InvalidOperationException("Captures require an isolated, unused history file.");
        AppData.Save("history.json", store.History);
        var folders = new[] { "Steam", "Photos", "Bibliothèques", "Windows", "OneDrive", "Documents", "Profils", "Récupération" };
        for (int i = 0; i < folders.Length; i++)
            store.EverythingElseFolders.Add(new EverythingElseFolder(folders[i], folders[i], "", "Exemple", "",
                (EverythingElseBucket)(i % 4), (long)(10 - i) << 30));
        var tiles = EverythingElseView.LayoutGroups(store.EverythingElseFolders.ToArray(), new Windows.Foundation.Rect(0, 0, 720, 320)).ToList();
        results["All map groups fit"] = tiles.Count == folders.Length && tiles.All(t => t.Frame.Left >= 0 && t.Frame.Top >= 0
            && t.Frame.Right <= 720 && t.Frame.Bottom <= 320);
        store.RefreshAllFilteredViews();
        async Task Capture(string name) => await Utilities.ScreenshotCapturer.CaptureMultiAsync(window, [AppData.Folder], name + ".png");
        foreach (var tab in Enum.GetValues<AppTab>())
        {
            store.SelectedTab = tab;
            await Capture(tab.ToString());
            if (tab == AppTab.Overview)
            {
                store.OverviewPage = OverviewSubPage.EverythingElse;
                await Capture("Map");
                store.OverviewPage = OverviewSubPage.Summary;
            }
            if (tab == AppTab.Optimization)
            {
                store.OptimizationSubTab = OptimizationSubTab.Maintenance;
                await Capture("Maintenance");
                store.OptimizationSubTab = OptimizationSubTab.StartupApps;
            }
        }
        if (window.Content is FrameworkElement root && root.FindName("OnboardingControl") is OnboardingOverlay welcome)
        {
            welcome.ShowWelcome();
            await Capture("Welcome");
            welcome.Visibility = Visibility.Collapsed;
        }
        store.SelectedTab = AppTab.Uninstaller;
        store.IsUninstallGridView = false;
        await Capture("AppsList");
        store.UninstallSubTab = UninstallerSubTab.Leftovers;
        await Capture("Leftovers");
        store.UninstallSubTab = UninstallerSubTab.CliTools;
        await Capture("CliTools");
        store.UninstallSubTab = UninstallerSubTab.InstalledApps;
        store.SetAppearance("light");
        store.SetLanguage("en");
        store.SelectedTab = AppTab.Overview;
        await Capture("OverviewLight");
    }
}
#endif
