#if PURGE_UX_TEST
using System.Diagnostics;
using System.Text.Json;
using Microsoft.UI.Xaml;
using PurgeWin.Services;
using PurgeWin.Models;
using PurgeWin.ViewModels;

namespace PurgeWin.Views;

internal static partial class ScopeIntegrationProbe
{
    public static async Task RunAsync(Window window)
    {
        var store = PurgeStore.Shared;
        var results = new Dictionary<string, bool>();
        var metrics = new Dictionary<string, object>();
        try
        {
            await Task.Delay(300);
            if (Environment.GetCommandLineArgs().Contains("--fixture-only"))
            {
                await CheckSelectionAsync(window, store, results);
            }
            else
            {
                await store.ScanEverythingAsync();
                results["All disks complete"] = !store.IsScanning && string.IsNullOrEmpty(store.ScanError);
                metrics["ALL"] = Counts(store);
                var roots = store.ActiveDriveRoots.ToArray();
                foreach (var root in roots.Reverse())
                {
                    if (store.LargeFileItems.Count > 0) store.LargeFileItems[0].IsSelected = true;
                    store.SetDrive(root);
                    await Wait(store);
                    var scope = store.CurrentScanContext.Scope;
                    results[$"Only {root} results"] = store.CacheItems.All(i => i.Paths.All(scope.CanDelete))
                        && store.DevItems.All(i => i.Paths.All(scope.CanDelete))
                        && store.LargeFileItems.All(i => scope.CanDelete(i.FullPath))
                        && store.OrphanLeftovers.All(i => scope.CanDelete(i.FullPath))
                        && store.CliTools.All(i => scope.CanDelete(i.Path));
                    results[$"Selection reset on {root}"] = store.SelectedLargeCount == 0 && store.SelectedCount == 0;
                    metrics[root] = Counts(store);
                }
                if (roots.Length > 1)
                {
                    var refresh = store.RefreshCurrentScopeAsync();
                    store.SetDrive(roots[^1]);
                    await refresh;
                    await Wait(store);
                    await Task.Delay(200);
                    results["Late scan cannot replace selected disk"] = store.Settings.SelectedDrive == roots[^1]
                        && store.LargeFileItems.All(i => store.CurrentScanContext.Scope.Contains(i.FullPath));
                    store.SetDrive("ALL");
                    await Wait(store);
                    var timer = Stopwatch.StartNew();
                    store.SetDrive(roots[^1]);
                    results["Cached scope switches immediately"] = !store.IsScanning && timer.ElapsedMilliseconds < 1500;
                    results["Cached selection stays empty"] = store.SelectedLargeCount == 0;
                }
                results["Automatic empty defaults to off"] = !store.AutoEmptyRecycleBin;
            }
        }
        catch (Exception ex) { metrics["error"] = ex.ToString(); results["probe"] = false; }
        await File.WriteAllTextAsync(Path.Combine(AppData.Folder, "scope-probe.json"), JsonSerializer.Serialize(new { results, metrics }, new JsonSerializerOptions { WriteIndented = true }));
        Environment.ExitCode = results.Values.All(v => v) ? 0 : 1;
        window.Close();
    }

    private static async Task CheckSelectionAsync(Window window, PurgeStore store, Dictionary<string, bool> results)
    {
        LargeFileItem Copy(string name, bool keeper = false) => new()
        {
            FullPath = Path.Combine(AppData.Folder, name), Name = name, FolderDisplay = AppData.Folder,
            Bytes = 3L << 30, LastModified = DateTime.Today, Category = LargeFileCategory.Video,
            DuplicateGroupId = "fixture", IsDuplicateKeeper = keeper, DuplicateGroupCount = 3
        };
        var original = Copy("Présentation.mp4", true);
        var visible = Copy("Présentation - visible.mp4");
        var hidden = Copy("Archive - présentation.mp4");
        store.LargePhase = ScanPhase.Done;
        store.LargeFileItems.Clear();
        foreach (var item in new[] { original, visible, hidden }) store.LargeFileItems.Add(item);
        store.LargeSearchQuery = "visible";
        store.ApplyLargeFilter();
        store.KeepOneOfEachDuplicate();
        results["Filtered duplicates"] = visible.IsSelected && !original.IsSelected && !hidden.IsSelected;
        store.LargeSearchQuery = "";
        store.ApplyLargeFilter();
        store.KeepOneOfEachDuplicate();
        results["Keep one"] = store.SelectedLargeCount == 2 && !original.IsSelected;
        store.LargeCategory = LargeFileCategory.Duplicate;
        store.ApplyLargeFilter();
        store.ChooseLargeKeeper(visible);
        results["Switch retained copy"] = visible.IsDuplicateKeeper && !original.IsDuplicateKeeper && !visible.IsSelected;
        store.LargeSort = LargeSortOption.Name;
        store.LargeCategory = LargeFileCategory.All;
        store.ApplyLargeFilter();
        results["Sort by name"] = store.FilteredLargeFiles.First() == hidden;
        var pinned = new OneDriveFileItem { Name = "Présentation.pdf", FolderDisplay = "OneDrive", FullPath = visible.FullPath,
            Bytes = 82L << 20, Category = LargeFileCategory.Other, LastModified = DateTime.Today.AddDays(-2), SyncState = OneDriveSyncState.Pinned };
        results["Pinned cloud copy protected"] = !pinned.CanEvictLocalCopy;
        results["Open map follows folder changes"] = await new EverythingElseView().CheckWatchAsync();
        var project = Directory.CreateDirectory(Path.Combine(AppData.Folder, "project-" + Guid.NewGuid()));
        var output = project.CreateSubdirectory(".next");
        await File.WriteAllTextAsync(Path.Combine(project.FullName, "package.json"), "{}");
        var build = new DevItem { Id = "test-build", Title = "Fixture", Subtitle = "Test", Explanation = "",
            Paths = [output.FullName], ProjectRoot = project.FullName, LastModified = DateTime.Now,
            Bytes = 100_000_000, Section = DevSectionKind.ProjectArtifact, Level = SafetyLevel.Medium };
        bool before = DevScanner.CanCleanNow(build, output.FullName);
        var runtime = output.CreateSubdirectory("dev");
        await File.WriteAllTextAsync(Path.Combine(runtime.FullName, "lock"), "busy");
        results["New build lock stops approved cleanup"] = before && !DevScanner.CanCleanNow(build, output.FullName);
        results["Keyboard keeps protected copy"] = !MainWindow.ToggleRow(visible) && !visible.IsSelected;
        results["Keyboard copies original path"] = MainWindow.RowPaths(visible).Single() == visible.FullPath;
        using (var group = new DevCard([build], false))
        {
            results["Project keyboard selection"] = MainWindow.ToggleRow(group) && build.IsSelected;
            group.ToggleSelection();
        }
        var otherBuild = new DevItem { Id = "second", Title = "Fixture", Subtitle = "Test", Explanation = "",
            Paths = [Path.Combine(project.FullName, ".turbo")], ProjectRoot = project.FullName, LastModified = DateTime.Now,
            Bytes = 10, Section = DevSectionKind.ProjectArtifact, Level = SafetyLevel.Safe, IsSelected = true };
        using (var mixed = new DevCard([build, otherBuild], false))
        {
            results["Project groups retain strictest rating"] = mixed.Checked == null && mixed.Item.Level == SafetyLevel.Medium
                && mixed.Item.Bytes == build.Bytes + otherBuild.Bytes;
            mixed.SetExpanded(true);
            mixed.ToggleSelection();
            results["Expand and select group"] = mixed.Children.Length == 2 && mixed.Checked == true;
            mixed.ToggleSelection();
        }
        var monday = new DateTime(2026, 12, 14, 12, 0, 0);
        var weekly = new AppSettings { ScheduledFrequency = "weekly", ScheduledPlanId = "weekly",
            CustomIntervalStart = DateOnly.FromDateTime(monday.AddDays(-3)) };
        var reminder = new ScheduleReminder();
        var first = new ScheduleApproval { ScheduleId = "weekly" };
        results["Missed reminder caught only at noon"] = !reminder.IsDue(weekly, first, monday.AddMinutes(-1))
            && reminder.IsDue(weekly, first, monday);
        first.SnoozedUntil = monday.AddHours(1);
        results["Defer review for one hour"] = !reminder.IsDue(weekly, first, monday.AddMinutes(59))
            && reminder.IsDue(weekly, first, monday.AddHours(1));
        first.LastRun = monday.AddHours(1);
        results["No duplicate automatic cleanup"] = !reminder.IsDue(weekly, first, monday.AddHours(3))
            && reminder.IsDue(weekly, first, monday.AddDays(7));
        var watcher = new DeletedAppWatcher();
        var watched = new DeletedApp("fixture", "Test", ["folder"]);
        var registered = new HashSet<string> { watched.Key };
        var missing = new HashSet<string>();
        watcher.Observe([watched], registered);
        watcher.Observe([], missing);
        results["No review after transient disappearance"] = watcher.Next == null;
        watcher.Observe([], missing);
        results["Review after two missing snapshots"] = watcher.Next == watched;
        watcher.Observe([watched], registered);
        results["Reinstallation withdraws review"] = watcher.Next == null;
        var preferences = new AppSettings { ScheduledFrequency = "weekly", SelectedDrive = "ALL" };
        var start = new DateOnly(2026, 12, 24);
        var schedule = new AppSettings { ScheduledFrequency = "custom", ScheduledPlanId = "sample",
            CustomIntervalStart = start, CustomIntervalAmount = 2, CustomIntervalUnit = "week" };
        var approval = new ScheduleApproval { ScheduleId = "sample", LastCustomAttempt = start.AddDays(14) };
        results["Custom intervals"] = ScheduledCleanup.IntervalDays(2, "month") == 60
            && ScheduledCleanup.IntervalDays(0, "week") == 0 && ScheduledCleanup.IntervalDays(366, "day") == 0;
        results["Custom due date after last run"] = ScheduledCleanup.CustomDueDate(schedule, approval) == start.AddDays(28);
        schedule.ScheduledPlanId = "replacement";
        results["New schedule resets due date"] = ScheduledCleanup.CustomDueDate(schedule, approval) == start.AddDays(14);
        var plan = ScheduledCleanup.Plan(preferences);
        preferences.ExcludedPaths.Add(AppData.Folder);
        results["Changed exclusions require a new schedule approval"] = plan != ScheduledCleanup.Plan(preferences);
        var history = new HistoryLog { Entries = Enumerable.Range(0, 105).Select(index =>
            new HistoryEntry { Date = DateTime.Today.AddDays(-index), FreedBytes = 10, ItemCount = 1 }).ToList() };
        AppData.Save("history-fixture.json", history);
        var restored = AppData.Load<HistoryLog>("history-fixture.json");
        results["Recap survives history rotation"] = restored.Entries.Count == 100 && restored.Summaries.Sum(i => i.Bytes) == 1050;
        if (Environment.GetCommandLineArgs().Contains("--capture-fixture"))
            await CaptureFixtureAsync(window, store, results, build, otherBuild, pinned);
        store.OptimizationPhase = ScanPhase.Scanning;
        store.InvalidateAnalysis();
        results["Interrupted scope reset"] = !store.IsScanning && store.SelectedLargeCount == 0;
        store.OptimizationPhase = ScanPhase.Done;
        foreach (var tab in Enum.GetValues<AppTab>())
        {
            store.SelectedTab = tab;
            await Task.Delay(120);
        }
        store.SetAppearance("dark");
        store.SetLanguage("en");
        await Task.Delay(150);
        store.SetAppearance("light");
        store.SetLanguage("fr");
        await Task.Delay(150);
        results["Navigation and localization"] = true;
    }

    private static object Counts(PurgeStore store) => new { Caches = store.CacheItems.Count, Dev = store.DevItems.Count,
        Large = store.LargeFileItems.Count, Apps = store.InstalledApps.Count, store.CacheBytes, store.DevBytes, store.LargeFileBytes };
    private static async Task Wait(PurgeStore store)
    {
        var deadline = DateTime.UtcNow.AddMinutes(2);
        while (store.IsScanning && DateTime.UtcNow < deadline) await Task.Delay(100);
        if (store.IsScanning) throw new TimeoutException("Scope scan timeout");
    }
}
public sealed partial class EverythingElseView
{
    internal async Task<bool> CheckWatchAsync()
    {
        _path = Directory.CreateDirectory(Path.Combine(AppData.Folder, "watch-" + Guid.NewGuid())).FullName;
        try
        {
            FolderSearch.Text = "fixture";
            WatchFolder(_path);
            await File.WriteAllTextAsync(Path.Combine(_path, "fixture.txt"), "map");
            for (int i = 0; i < 45 && _visible.Count == 0; i++) await Task.Delay(100);
            return _visible.Count == 1 && _visible[0].Bytes == 3 && FolderSearch.Text == "fixture";
        }
        finally { StopWatching(); }
    }
}
#endif
