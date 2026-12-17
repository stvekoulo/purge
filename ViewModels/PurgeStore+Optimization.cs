using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using PurgeWin.Models;
using PurgeWin.Services;
using PurgeWin.Utilities;

namespace PurgeWin.ViewModels;

public sealed partial class PurgeStore
{
    public ObservableCollection<StartupAppItem> StartupItems { get; } = new BulkObservableCollection<StartupAppItem>();
    public ObservableCollection<StartupAppItem> FilteredStartupItems { get; } = new BulkObservableCollection<StartupAppItem>();
    public ObservableCollection<MaintenanceTaskItem> MaintenanceTasks { get; } =
        new(MaintenanceRunner.CreateDefaultTasks());

    [ObservableProperty] public partial ScanPhase OptimizationPhase { get; set; }
    [ObservableProperty] public partial OptimizationSubTab OptimizationSubTab { get; set; } = OptimizationSubTab.StartupApps;
    [ObservableProperty] public partial string StartupSearchQuery { get; set; } = "";

    public int EnabledStartupCount => StartupItems.Count(i => i.IsEnabled);
    public int DisabledStartupCount => StartupItems.Count(i => !i.IsEnabled);
    public int SelectedMaintenanceCount => MaintenanceTasks.Count(t => t.IsSelected);

    public string OptimizationSubtitle => StartupItems.Count == 0 && OptimizationPhase != ScanPhase.Done
        ? EmptyScanText(OptimizationPhase)
        : Loc.T(
            $"{EnabledStartupCount} active{(EnabledStartupCount > 1 ? "s" : "")} au démarrage · {DisabledStartupCount} désactivée{(DisabledStartupCount > 1 ? "s" : "")} · {MaintenanceTasks.Count} outils système",
            $"{EnabledStartupCount} enabled at login · {DisabledStartupCount} disabled · {MaintenanceTasks.Count} system tasks");

    public Task ScanOptimizationAsync() => RunScanAsync(
        Loc.T("Optimisation & démarrage", "Optimization & startup"),
        p => OptimizationPhase = p,
        c => StartupManagerService.ScanAsync(c.Token),
        items =>
        {
            Replace(StartupItems, items, item => item.PropertyChanged += (_, _) => NotifyOptimizationChanged());
            ApplyOptimizationFilter();
            NotifyOptimizationChanged();
        });

    public void ApplyOptimizationFilter()
    {
        var q = StartupSearchQuery.Trim();
        var items = StartupItems.AsEnumerable();
        if (!string.IsNullOrEmpty(q))
        {
            items = items.Where(i =>
                i.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                i.Publisher.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                i.Command.Contains(q, StringComparison.OrdinalIgnoreCase));
        }
        Replace(FilteredStartupItems, items);
        NotifyOptimizationChanged();
    }

    public bool ToggleStartupApp(StartupAppItem item, bool enabled)
    {
        if (item.IsEnabled == enabled) return true;
        var ok = StartupManagerService.SetStartupEnabled(item, enabled);
        NotifyOptimizationChanged();
        return ok;
    }

    private static void MaintenanceFailed(MaintenanceTaskItem? task, Exception ex)
    {
        App.LogCrash("Maintenance " + task?.Id, ex);
        if (task is null) return;
        task.IsRunning = false;
        task.LastSucceeded = false;
        task.LastResultFr = "Échec inattendu : " + ex.Message;
        task.LastResultEn = "Unexpected failure: " + ex.Message;
    }

    public async Task RunSingleMaintenanceAsync(MaintenanceTaskItem task)
    {
        if (IsScanning || IsCleaning) return;
        IsCleaning = true;
        CleaningLabel = task.Title;
        NotifyScope();
        try
        {
            var (freed, _) = await MaintenanceRunner.RunTaskAsync(task, CreateScope());
            if (freed > 0)
                RecordOutcome(new CleanOutcome(freed, 1, [task.Title], []), "optimization");
            RefreshDisk();
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { MaintenanceFailed(task, ex); }
        finally
        {
            IsCleaning = false;
            CleaningLabel = "";
            NotifyScope();
            NotifyOptimizationChanged();
        }
    }

    public async Task RunSelectedMaintenanceAsync()
    {
        var picked = MaintenanceTasks.Where(t => t.IsSelected).ToList();
        if (IsScanning || IsCleaning || picked.Count == 0) return;

        IsCleaning = true;
        NotifyScope();
        long totalFreed = 0;
        int okCount = 0;
        var completed = new List<string>();
        MaintenanceTaskItem? current = null;
        try
        {
            for (int i = 0; i < picked.Count; i++)
            {
                var task = current = picked[i];
                CleaningLabel = $"{task.Title} ({i + 1}/{picked.Count})…";
                var (freed, ok) = await MaintenanceRunner.RunTaskAsync(task, CreateScope());
                totalFreed += freed;
                if (ok) { okCount++; completed.Add(task.Title); }
            }
            if (totalFreed > 0)
                RecordOutcome(new CleanOutcome(totalFreed, okCount, completed, []), "optimization");
            RefreshDisk();
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { MaintenanceFailed(current, ex); }
        finally
        {
            IsCleaning = false;
            CleaningLabel = "";
            NotifyScope();
            NotifyOptimizationChanged();
        }
    }

    public void RefreshOptimizationLocalization()
    {
        foreach (var item in StartupItems) item.RefreshLocalizedText();
        foreach (var task in MaintenanceTasks) task.RefreshLocalizedText();
        NotifyOptimizationChanged();
    }

    public void NotifyOptimizationChanged()
    {
        OnPropertyChanged(nameof(EnabledStartupCount));
        OnPropertyChanged(nameof(DisabledStartupCount));
        OnPropertyChanged(nameof(SelectedMaintenanceCount));
        OnPropertyChanged(nameof(OptimizationSubtitle));
    }
}
