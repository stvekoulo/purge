using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using PurgeWin.Controls;
using PurgeWin.Models;
using PurgeWin.Theme;
using PurgeWin.Utilities;
using PurgeWin.ViewModels;

namespace PurgeWin.Views;

public sealed partial class OptimizationView : UserControl
{
    private PurgeStore Store => PurgeStore.Shared;

    public OptimizationView()
    {
        InitializeComponent();
        StartupListView.ItemsSource = Store.FilteredStartupItems;
        MaintenanceListView.ItemsSource = Store.MaintenanceTasks;
        foreach (var task in Store.MaintenanceTasks)
            task.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MaintenanceTaskItem.IsSelected)) SyncUi(); };
        Store.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(PurgeStore.OptimizationSubtitle) or nameof(PurgeStore.IsCleaning)
                or nameof(PurgeStore.IsScanning) or nameof(PurgeStore.OptimizationPhase) or nameof(PurgeStore.OptimizationSubTab))
                SyncUi();
        };
        Loc.LanguageChanged += () => { Store.RefreshOptimizationLocalization(); SyncUi(); };
        ThemeBrushes.ThemeChanged += () => { Store.RefreshOptimizationLocalization(); SyncUi(); };
        if (Store.StartupItems.Count == 0 && Store.OptimizationPhase == ScanPhase.NotScanned)
            _ = Store.ScanOptimizationAsync();
        SyncUi();
    }

    private void SyncUi()
    {
        if (DispatcherQueue is { } q && !q.HasThreadAccess) { q.TryEnqueue(SyncUi); return; }
        PageTitle.Text = Loc.T("Optimisation", "Optimization");
        SubtitleText.Text = Store.OptimizationSubtitle;

        ScanBtn.IsBusy = Store.OptimizationPhase == ScanPhase.Scanning;
        ScanBtn.Content = Store.OptimizationPhase == ScanPhase.Scanning
            ? Loc.T("Analyse en cours…", "Scanning…")
            : Loc.T("Actualiser", "Refresh");
        bool isStartup = Store.OptimizationSubTab == OptimizationSubTab.StartupApps;
        ScanBtn.IsEnabled = !Store.IsCleaning && !Store.IsScanning && Store.HasActiveDrives;
        ScanBtn.Visibility = isStartup ? Visibility.Visible : Visibility.Collapsed;
        StartupListView.IsEnabled = ScanBtn.IsEnabled;
        RunMaintenanceBtn.Visibility = SelectTasks.Visibility = isStartup ? Visibility.Collapsed : Visibility.Visible;
        MaintenanceListView.IsEnabled = SelectTasks.IsEnabled = !Store.IsCleaning && Store.OptimizationPhase != ScanPhase.Scanning;

        int selTasks = Store.SelectedMaintenanceCount;
        SelectTasks.Content = Loc.T("Tout sélectionner", "Select all");
        SelectTasks.IsChecked = selTasks == 0 ? false : selTasks == Store.MaintenanceTasks.Count ? true : null;
        RunMaintenanceBtn.IsBusy = Store.IsCleaning;
        RunMaintenanceBtn.Content = Store.IsCleaning
            ? Loc.T("En cours…", "Running…")
            : selTasks > 0
                ? Loc.T($"Exécuter la maintenance ({selTasks})", $"Run maintenance ({selTasks})")
                : Loc.T("Exécuter la maintenance", "Run maintenance");
        RunMaintenanceBtn.IsEnabled = !Store.IsCleaning && !Store.IsScanning && selTasks > 0;

        TabStartupBtn.Content = $"{Loc.T("Applications au démarrage", "Startup Apps")} ({Store.StartupItems.Count})";
        TabMaintenanceBtn.Content = $"{Loc.T("Maintenance système", "System Maintenance")} ({Store.MaintenanceTasks.Count})";
        TabStartupBtn.Variant = isStartup ? PurgeButtonVariant.Secondary : PurgeButtonVariant.Soft;
        TabMaintenanceBtn.Variant = !isStartup ? PurgeButtonVariant.Secondary : PurgeButtonVariant.Soft;

        SearchBox.Visibility = isStartup ? Visibility.Visible : Visibility.Collapsed;
        SearchBox.PlaceholderText = Loc.T("Rechercher une application…", "Search startup apps…");

        ToolbarHint.Text = isStartup
            ? Loc.T("Choisissez les applications qui se lancent à l’ouverture de votre session Windows.",
                "Choose which apps open when you sign in to Windows.")
            : Loc.T("Choisissez les tâches à exécuter sur ce PC. Les résultats s’affichent sous chaque tâche.",
                "Choose tasks to run on this PC. Results appear below each task.");

        StartupListView.Visibility = isStartup && Store.FilteredStartupItems.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        MaintenanceListView.Visibility = !isStartup ? Visibility.Visible : Visibility.Collapsed;
        EmptyState.Visibility = isStartup && Store.FilteredStartupItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyTitle.Text = Store.OptimizationPhase == ScanPhase.Scanning
            ? Loc.T("Inspection du démarrage Windows…", "Inspecting Windows startup…")
            : Loc.T("Aucune application au démarrage", "No startup applications found");
        if (Store.OptimizationPhase == ScanPhase.Failed)
            EmptyTitle.Text = Store.OptimizationSubtitle;
        else if (Store.StartupItems.Count > 0)
            EmptyTitle.Text = Loc.T("Aucune application ne correspond", "No matching startup apps");
        EmptySubtitle.Text = Loc.T(
            "Aucune entrée correspondante dans le registre ou le dossier Démarrage.",
            "No matching entries in Windows Registry or Startup folder.");
    }

    private void OnScanClick(object sender, RoutedEventArgs e) => _ = Store.ScanOptimizationAsync();

    private async void OnRunSelectedMaintenanceClick(object sender, RoutedEventArgs e)
    {
        if (Store.OptimizationSubTab == OptimizationSubTab.Maintenance && RunMaintenanceBtn.IsEnabled)
            await Store.RunSelectedMaintenanceAsync();
    }

    private void OnSelectTasks(object sender, RoutedEventArgs e)
    {
        bool select = Store.SelectedMaintenanceCount != Store.MaintenanceTasks.Count;
        foreach (var task in Store.MaintenanceTasks) task.IsSelected = select;
    }

    private void OnTabStartupClick(object sender, RoutedEventArgs e)
    {
        Store.OptimizationSubTab = OptimizationSubTab.StartupApps;
    }

    private void OnTabMaintenanceClick(object sender, RoutedEventArgs e)
    {
        Store.OptimizationSubTab = OptimizationSubTab.Maintenance;
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => Hint.AfterTyping(SearchBox, text =>
    {
        Store.StartupSearchQuery = text;
        Store.ApplyOptimizationFilter();
    });

    private void OnStartupItemToggled(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleSwitch toggle && toggle.DataContext is StartupAppItem item)
        {
            if (item.IsEnabled == toggle.IsOn) return;
            if (!toggle.IsLoaded || !toggle.IsEnabled || !Store.StartupItems.Contains(item) || Store.IsCleaning || Store.IsScanning)
            {
                toggle.IsOn = item.IsEnabled;
                return;
            }
            if (!Store.ToggleStartupApp(item, toggle.IsOn))
            {
                toggle.IsOn = item.IsEnabled;
                ToolbarHint.Text = Loc.T($"Windows a refusé la modification de {item.DisplayName}.",
                    $"Windows could not change the startup setting for {item.DisplayName}.");
            }
        }
    }

    private async void OnRunSingleTaskClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: MaintenanceTaskItem task })
            await Store.RunSingleMaintenanceAsync(task);
    }

    private void OnRevealLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button) return;
        Hint.Set(button, Loc.T("Afficher dans l’Explorateur", "Show in File Explorer"));
    }

    private void OnRevealClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path } && !string.IsNullOrWhiteSpace(path))
            ExplorerReveal.Show(path);
    }

    private void OnRowPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Border border)
            border.BorderBrush = ThemeBrushes.Get("ActionPrimary");
    }

    private void OnRowPointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Border border)
            border.BorderBrush = ThemeBrushes.Get("Hairline");
    }
}
