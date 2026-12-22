using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PurgeWin.Controls;
using PurgeWin.Models;
using PurgeWin.Theme;
using PurgeWin.Utilities;
using PurgeWin.ViewModels;

namespace PurgeWin.Views;

public sealed partial class UninstallerView : UserControl
{
    private readonly CoalescedRefresh _refresh;
    private PurgeStore Store => PurgeStore.Shared;

    public UninstallerView()
    {
        InitializeComponent();
        _refresh = new(DispatcherQueue, SyncUi);
        AppsGridView.ItemsSource = Store.FilteredInstalledApps;
        AppsListView.ItemsSource = Store.FilteredInstalledApps;
        LeftoversListView.ItemsSource = Store.FilteredOrphanLeftovers;
        CliListView.ItemsSource = Store.FilteredCliTools;
        Loc.LanguageChanged += SyncUi;
        ThemeBrushes.ThemeChanged += SyncUi;
        // Every store change reaches this view: listen only while it is shown.
        Loaded += (_, _) => { Store.PropertyChanged += OnStoreChanged; SyncUi(); };
        Unloaded += (_, _) => Store.PropertyChanged -= OnStoreChanged;
        SyncUi();
    }

    private void OnStoreChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => _refresh.Request();

    private void SyncUi()
    {
        if (DispatcherQueue is { } q && !q.HasThreadAccess) { q.TryEnqueue(SyncUi); return; }
        PageTitle.Text = Loc.T("Désinstalleur", "Uninstaller");
        SubtitleText.Text = Store.IsCleaning && Store.CleaningLabel.Length > 0 ? Store.CleaningLabel : Store.UninstallSubtitle;

        ScanBtn.IsBusy = Store.UninstallPhase == ScanPhase.Scanning;
        ScanBtn.Content = Store.UninstallPhase == ScanPhase.Scanning
            ? Loc.T("Analyse en cours…", "Scanning…")
            : Loc.T("Analyser", "Scan");
        ScanBtn.IsEnabled = !Store.IsCleaning && !Store.IsScanning && Store.HasActiveDrives;

        CleanSelectedBtn.IsBusy = Store.IsCleaning;
        if (Store.IsCleaning)
        {
            CleanSelectedBtn.Content = Loc.T("En cours…", "Working…"); // the step is told under the page title
        }
        else
        {
            CleanSelectedBtn.Content = Store.SelectedUninstallCount > 0
                ? Store.UninstallSubTab == UninstallerSubTab.InstalledApps
                    ? Loc.T($"Désinstaller ({Store.SelectedUninstallCount})",
                            $"Uninstall ({Store.SelectedUninstallCount})")
                    : Loc.T($"Nettoyer ({ByteFormatter.Format(Store.SelectedUninstallBytes)})", $"Clean ({ByteFormatter.Format(Store.SelectedUninstallBytes)})")
                : Store.UninstallSubTab == UninstallerSubTab.InstalledApps
                    ? Loc.T("Désinstaller la sélection", "Uninstall Selected")
                    : Loc.T("Nettoyer la sélection", "Clean Selected");
        }
        CleanSelectedBtn.IsEnabled = Store.SelectedUninstallCount > 0 && !Store.IsScanning && !Store.IsCleaning;
        AppsGridView.IsEnabled = AppsListView.IsEnabled = LeftoversListView.IsEnabled = CliListView.IsEnabled =
            !Store.IsCleaning && Store.UninstallPhase != ScanPhase.Scanning;

        SelectAllCheck.Content = Loc.T("Tout sélectionner", "Select all");
        SelectAllCheck.IsChecked = Store.IsAllUninstallSelected;

        TabAppsBtn.Content = $"{Loc.T("Applications installées", "Installed Apps")}  {Store.InstalledApps.Count}";
        TabLeftoversBtn.Content = $"{Loc.T("Restes possibles", "Possible Leftovers")}  {Store.OrphanLeftovers.Count}";
        TabCliBtn.Content = $"{Loc.T("Outils CLI", "CLI Tools")}  {Store.CliTools.Count}";

        TabAppsBtn.Variant = Store.UninstallSubTab == UninstallerSubTab.InstalledApps ? PurgeButtonVariant.Secondary : PurgeButtonVariant.Soft;
        TabLeftoversBtn.Variant = Store.UninstallSubTab == UninstallerSubTab.Leftovers ? PurgeButtonVariant.Secondary : PurgeButtonVariant.Soft;
        TabCliBtn.Variant = Store.UninstallSubTab == UninstallerSubTab.CliTools ? PurgeButtonVariant.Secondary : PurgeButtonVariant.Soft;

        SearchBox.PlaceholderText = Loc.T("Rechercher…", "Search…");
        int hidden = Store.SelectedUninstallCount - Store.UninstallSubTab switch
        {
            UninstallerSubTab.InstalledApps => Store.FilteredInstalledApps.Count(i => i.IsSelected),
            UninstallerSubTab.Leftovers => Store.FilteredOrphanLeftovers.Count(i => i.IsSelected),
            _ => Store.FilteredCliTools.Count(i => i.IsSelected),
        };
        SelectionSummary.Text = (hidden > 0 ? Loc.T($"{hidden} hors filtre · ", $"{hidden} hidden · ") : "") + Store.SelectedUninstallSummaryText;
        ToolTipService.SetToolTip(SelectionSummary, SelectionSummary.Text);
        Hint.Set(SortCombo, Loc.T("Trier par", "Sort by"));
        SortLargestItem.Content = Loc.T("Plus gros", "Largest");
        SortSmallestItem.Content = Loc.T("Plus petits", "Smallest");
        SortNameAZItem.Content = Loc.T("Nom (A à Z)", "Name (A to Z)");
        Hint.Set(ViewGridBtn, Loc.T("Affichage en grille", "Grid view"));
        Hint.Set(ViewListBtn, Loc.T("Affichage en liste", "List view"));

        bool isApps = Store.UninstallSubTab == UninstallerSubTab.InstalledApps;
        SortCombo.Visibility = isApps ? Visibility.Visible : Visibility.Collapsed;
        ViewSwitcher.Visibility = isApps ? Visibility.Visible : Visibility.Collapsed;

        int activeCount = Store.UninstallSubTab switch
        {
            UninstallerSubTab.InstalledApps => Store.FilteredInstalledApps.Count,
            UninstallerSubTab.Leftovers => Store.FilteredOrphanLeftovers.Count,
            _ => Store.FilteredCliTools.Count,
        };

        if (isApps)
        {
            AppsGridView.Visibility = Store.IsUninstallGridView && activeCount > 0 ? Visibility.Visible : Visibility.Collapsed;
            AppsListView.Visibility = !Store.IsUninstallGridView && activeCount > 0 ? Visibility.Visible : Visibility.Collapsed;
            LeftoversListView.Visibility = Visibility.Collapsed;
            CliListView.Visibility = Visibility.Collapsed;

            ViewGridBtn.Background = Store.IsUninstallGridView ? ThemeBrushes.Get("SurfaceRaised") : new SolidColorBrush(Colors.Transparent);
            ViewListBtn.Background = !Store.IsUninstallGridView ? ThemeBrushes.Get("SurfaceRaised") : new SolidColorBrush(Colors.Transparent);
            if (ViewGridBtn.Content is FontIcon gi) gi.Foreground = ThemeBrushes.Get(Store.IsUninstallGridView ? "TextPrimary" : "TextSecondary");
            if (ViewListBtn.Content is FontIcon li) li.Foreground = ThemeBrushes.Get(!Store.IsUninstallGridView ? "TextPrimary" : "TextSecondary");
        }
        else
        {
            AppsGridView.Visibility = Visibility.Collapsed;
            AppsListView.Visibility = Visibility.Collapsed;
            LeftoversListView.Visibility = Store.UninstallSubTab == UninstallerSubTab.Leftovers && activeCount > 0 ? Visibility.Visible : Visibility.Collapsed;
            CliListView.Visibility = Store.UninstallSubTab == UninstallerSubTab.CliTools && activeCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        EmptyState.Visibility = activeCount == 0 ? Visibility.Visible : Visibility.Collapsed;
        SelectAllCheck.IsEnabled = activeCount > 0 && !Store.IsScanning && !Store.IsCleaning;
        EmptyTitle.Text = Store.UninstallPhase == ScanPhase.Scanning ? Loc.T("Analyse en cours…", "Scanning…")
            : Loc.T("Aucun élément à afficher", "No items to display");
        EmptySubtitle.Text = Store.UninstallPhase switch
        {
            ScanPhase.Scanning => "",
            ScanPhase.Done when Store.UninstallSearchQuery.Trim().Length > 0 =>
                Loc.T("Modifiez ou effacez la recherche.", "Change or clear the search."),
            ScanPhase.Done => Loc.T("Rien de ce type sur ce périmètre.", "Nothing of this kind in this scope."),
            ScanPhase.Failed => Loc.T("L’analyse a été interrompue. Relancez-la.", "The scan was interrupted. Run it again."),
            _ => Loc.T("Lancez une analyse pour voir vos applications, les restes d’applications supprimées et vos outils en ligne de commande.",
                "Run a scan to see your apps, leftovers from deleted apps and command-line tools.")
        };
    }

    private void OnScanClick(object sender, RoutedEventArgs e) => _ = Store.ScanUninstallerAsync();

    private void OnSelectAllClick(object sender, RoutedEventArgs e) =>
        Store.SelectAllUninstall(SelectAllCheck.IsChecked == true);

    private async void OnCleanSelectedClick(object sender, RoutedEventArgs e)
    {
        if (Store.UninstallSubTab == UninstallerSubTab.InstalledApps)
        {
            var picked = Store.InstalledApps.Where(a => a.IsSelected).ToList();
            if (picked.Count > 0)
                await UninstallReviewDialog.ShowBatchAsync(XamlRoot, picked, Store);
            return;
        }

        IEnumerable<DeletionConfirmDialog.Candidate> Candidates() => Store.UninstallSubTab switch
        {
            UninstallerSubTab.Leftovers => Store.OrphanLeftovers.Where(o => o.IsSelected)
                .Select(o => new DeletionConfirmDialog.Candidate(o.FolderName, o.FullPath, o.Bytes, SafetyLevel.Medium)).ToList(),
            _ => Store.CliTools.Where(c => c.IsSelected)
                .Select(c => new DeletionConfirmDialog.Candidate(c.Name, c.Path, c.Bytes, SafetyLevel.Medium)).ToList(),
        };
        if (await DeletionConfirmDialog.ConfirmAsync(XamlRoot, Candidates))
            await Store.CleanSelectedUninstallAsync();
    }

    private void OnTabAppsClick(object sender, RoutedEventArgs e) { Store.UninstallSubTab = UninstallerSubTab.InstalledApps; SyncUi(); }
    private void OnTabLeftoversClick(object sender, RoutedEventArgs e) { Store.UninstallSubTab = UninstallerSubTab.Leftovers; SyncUi(); }
    private void OnTabCliClick(object sender, RoutedEventArgs e) { Store.UninstallSubTab = UninstallerSubTab.CliTools; SyncUi(); }

    private void OnViewGridClick(object sender, RoutedEventArgs e) { Store.IsUninstallGridView = true; SyncUi(); }
    private void OnViewListClick(object sender, RoutedEventArgs e) { Store.IsUninstallGridView = false; SyncUi(); }

    private void OnSortChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SortCombo?.SelectedItem is ComboBoxItem item && Enum.TryParse<AppSortOption>(item.Tag?.ToString(), out var sort))
        {
            Store.UninstallSortOption = sort;
            Store.ApplyUninstallFilter();
        }
    }

    private void OnAppGridItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is InstalledAppItem { CanUninstall: true } app)
        {
            app.IsSelected = !app.IsSelected;
            Store.NotifyUninstallSelection();
        }
    }

    private void OnRevealLoaded(object sender, RoutedEventArgs e) =>
        Hint.Set((Button)sender, Loc.T("Afficher dans l’Explorateur", "Show in File Explorer"));

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => Hint.AfterTyping(SearchBox, text =>
    {
        Store.UninstallSearchQuery = text;
        Store.ApplyUninstallFilter();
    });

    private async void OnLaunchUninstallClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: InstalledAppItem app })
            await UninstallReviewDialog.ShowAsync(XamlRoot, app, Store);
    }

    private void OnRevealClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string p } && !string.IsNullOrEmpty(p))
            ExplorerReveal.Show(p);
    }
}
