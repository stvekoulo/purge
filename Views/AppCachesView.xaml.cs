using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PurgeWin.Models;
using PurgeWin.Theme;
using PurgeWin.Utilities;
using PurgeWin.ViewModels;

namespace PurgeWin.Views;

public sealed partial class AppCachesView : UserControl
{
    private readonly BulkObservableCollection<CacheItem> _visible = [];
    private bool _selecting;
    private PurgeStore Store => PurgeStore.Shared;

    public AppCachesView()
    {
        InitializeComponent();
        ItemsList.ItemsSource = _visible;
        Store.FilteredCacheItems.CollectionChanged += (_, _) => RefreshResults();
        RefreshResults();
        PurgeStore.Shared.PropertyChanged += OnStoreChanged;
        Loc.LanguageChanged += RefreshResults;
        ThemeBrushes.ThemeChanged += UpdateUI;
        Loaded += (_, _) => UpdateUI();
    }

    private void OnStoreChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (!_selecting && e.PropertyName is nameof(PurgeStore.IsScanning) or nameof(PurgeStore.IsCleaning)
            or nameof(PurgeStore.HasActiveDrives) or nameof(PurgeStore.SelectedSummaryText) or nameof(PurgeStore.CachePhase))
            UpdateUI();
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => RefreshResults();

    private void RefreshResults()
    {
        if (ItemsList is null || SearchBox is null) return;
        var q = SearchBox.Text.Trim();
        bool Match(CacheItem item) => q.Length == 0 || item.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
            || item.Explanation.Contains(q, StringComparison.OrdinalIgnoreCase)
            || item.Paths.Any(path => path.Contains(q, StringComparison.OrdinalIgnoreCase));
        var matches = Store.CacheItems.Where(Match).ToList();
        TxtFilterAll.Text = $"{Loc.T("Tout", "All")}  {matches.Count}";
        TxtFilterSafe.Text = $"{Loc.T("Sûr à nettoyer", "Safe to clean")}  {matches.Count(i => i.IsSafe)}";
        TxtFilterCheck.Text = $"{Loc.T("À vérifier", "Check first")}  {matches.Count(i => !i.IsSafe)}";
        var results = Store.FilteredCacheItems.Where(Match);
        _visible.ReplaceAll(CmbSort.SelectedIndex switch
        {
            3 => results.OrderBy(i => i.Bytes),
            4 => results.OrderBy(i => i.LastModified),
            _ => results
        });
        UpdateUI();
    }

    private void OnResetFilters(object sender, RoutedEventArgs e)
    {
        SearchBox.Text = "";
        Store.SetFilter(SafetyFilter.All);
    }

    private void UpdateUI()
    {
        if (DispatcherQueue is { } q && !q.HasThreadAccess) { q.TryEnqueue(UpdateUI); return; }
        var store = PurgeStore.Shared;

        TxtPageTitle.Text = Loc.T("Caches d'applications", "App Caches");
        TxtSubtitle.Text = store.CacheSubtitle;
        SearchBox.PlaceholderText = Loc.T("Rechercher un cache…", "Search caches…");
        ItemsList.Visibility = _visible.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyPanel.Visibility = _visible.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = store.CacheItems.Count > 0 ? Loc.T("Aucun cache ne correspond", "No matching caches") : store.CacheSubtitle;
        ResetFilters.Visibility = store.CacheItems.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ResetFilters.Content = Loc.T("Réinitialiser les filtres", "Reset filters");

        BtnScan.IsBusy = store.CachePhase == ScanPhase.Scanning;
        BtnScan.Content = store.CachePhase == ScanPhase.Scanning
            ? Loc.T("Analyse en cours...", "Scanning...")
            : Loc.T("Analyser", "Scan");
        BtnScan.IsEnabled = !store.IsCleaning && !store.IsScanning && store.HasActiveDrives;

        BtnCleanSelected.IsBusy = store.IsCleaning;
        if (store.IsCleaning)
        {
            BtnCleanSelected.Content = Loc.T("Nettoyage en cours...", "Cleaning...");
        }
        else
        {
            BtnCleanSelected.Content = store.SelectedBytes > 0
                ? Loc.T($"Nettoyer ({ByteFormatter.Format(store.SelectedBytes)})", $"Clean ({ByteFormatter.Format(store.SelectedBytes)})")
                : Loc.T("Nettoyer la sélection", "Clean Selected");
        }
        BtnCleanSelected.IsEnabled = store.SelectedCount > 0 && BtnScan.IsEnabled;

        // Other sections may scan meanwhile: this list stays usable.
        ItemsList.IsEnabled = !store.IsCleaning && store.CachePhase != ScanPhase.Scanning;
        var safe = _visible.Count(i => i.IsSafe);
        var selected = _visible.Count(i => i.IsSelected);
        var hidden = store.SelectedCount - selected;
        var safeFirst = store.CurrentFilter == SafetyFilter.All && safe != _visible.Count;
        ChkSelectAll.Content = safeFirst && selected != _visible.Count
            ? Loc.T("Tout sélectionner (sûrs)", "Select all safe") : Loc.T("Tout sélectionner", "Select all");
        ChkSelectAll.IsEnabled = BtnScan.IsEnabled && _visible.Count > 0 && (!safeFirst || safe > 0 || selected > 0);
        ChkSelectAll.IsChecked = selected == 0 ? false : selected == _visible.Count ? true : null;
        var review = _visible.Where(i => !i.IsSafe && !i.IsSelected).ToList();
        AddReview.Visibility = safeFirst && review.Count > 0 && !_visible.Any(i => i.IsSafe && !i.IsSelected)
            ? Visibility.Visible : Visibility.Collapsed;
        AddReview.IsEnabled = BtnScan.IsEnabled;
        var size = ByteFormatter.Format(review.Sum(i => i.Bytes));
        AddReview.Content = Loc.T($"+ {review.Count} à vérifier ({size})", $"+ {review.Count} to review ({size})");
        HiddenText.Text = hidden > 0 ? Loc.T($"{hidden} hors filtre", $"{hidden} hidden") : "";
        SortLargestItem.Content = Loc.T("Plus gros", "Largest");
        SortNameItem.Content = Loc.T("Nom", "Name");
        SortDateItem.Content = Loc.T("Plus récents", "Newest");
        SortSmallestItem.Content = Loc.T("Plus petits", "Smallest");
        SortOldestItem.Content = Loc.T("Plus anciens", "Oldest");

        UpdateChipStyles();
    }

    private void UpdateChipStyles()
    {
        var filter = PurgeStore.Shared.CurrentFilter;
        var activeBrush = ThemeBrushes.Get(this, "FillSecondary");
        var inactiveBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);

        ChipAll.Background = filter == SafetyFilter.All ? activeBrush : inactiveBrush;
        ChipSafe.Background = filter == SafetyFilter.Safe ? activeBrush : inactiveBrush;
        ChipCheck.Background = filter == SafetyFilter.CheckFirst ? activeBrush : inactiveBrush;
    }

    private async void BtnScan_Click(object sender, RoutedEventArgs e) =>
        await PurgeStore.Shared.ScanAppCachesAsync();

    private async void BtnCleanSelected_Click(object sender, RoutedEventArgs e)
    {
        if (await DeletionConfirmDialog.ConfirmAsync(XamlRoot, () => PurgeStore.Shared.CacheItems
            .Where(i => i.IsSelected).Select(DeletionConfirmDialog.Cache)))
            await PurgeStore.Shared.CleanSelectedAsync();
    }

    private void ChipAll_Click(object sender, RoutedEventArgs e) =>
        PurgeStore.Shared.SetFilter(SafetyFilter.All);

    private void ChipSafe_Click(object sender, RoutedEventArgs e) =>
        PurgeStore.Shared.SetFilter(SafetyFilter.Safe);

    private void ChipCheck_Click(object sender, RoutedEventArgs e) =>
        PurgeStore.Shared.SetFilter(SafetyFilter.CheckFirst);

    private void ChkSelectAll_Click(object sender, RoutedEventArgs e)
    {
        bool select = _visible.Any(i => !i.IsSelected && (Store.CurrentFilter != SafetyFilter.All || i.IsSafe));
        SelectVisibleCaches(select);
    }

    private void OnAddReview(object sender, RoutedEventArgs e) => SelectVisibleCaches(true, includeReview: true);

    public void SelectVisibleCaches(bool select, bool includeReview = false)
    {
        if (!BtnScan.IsEnabled) return;
        _selecting = true;
        try
        {
            foreach (var item in _visible)
                if (!select || includeReview || Store.CurrentFilter != SafetyFilter.All || item.IsSafe)
                    item.IsSelected = select;
        }
        finally
        {
            _selecting = false;
            Store.NotifySelection();
        }
    }

    private void CmbSort_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CmbSort is null) return;
        var sort = CmbSort.SelectedIndex switch
        {
            1 => SortOrder.Name,
            2 => SortOrder.DateModified,
            _ => SortOrder.Largest
        };
        PurgeStore.Shared.SetSort(sort);
    }

    private void OnRevealLoaded(object sender, RoutedEventArgs e) =>
        Hint.Set((Button)sender, Loc.T("Afficher dans l’Explorateur", "Show in File Explorer"));

    private void OnExcludeLoaded(object sender, RoutedEventArgs e) =>
        Hint.Set((Button)sender, Loc.T("Exclure le dossier", "Exclude folder"));

    private void OnRevealClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: CacheItem item } && item.Paths.Count > 0)
            ExplorerReveal.Show(item.Paths[0]);
    }

    private async void OnExcludeClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: CacheItem item } || item.Paths.Count == 0 || XamlRoot is null) return;
        var context = Store.CurrentScanContext;
        var choices = new ListBox { ItemsSource = item.Paths.ToArray(), SelectedIndex = 0, MaxHeight = 250, MaxWidth = 440 };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ThemeBrushes.IsDarkTheme() ? ElementTheme.Dark : ElementTheme.Light,
            Title = Loc.T("Exclure ce dossier des analyses ?", "Exclude this folder from scans?"),
            Content = choices,
            PrimaryButtonText = Loc.T("Exclure", "Exclude"),
            CloseButtonText = Loc.T("Annuler", "Cancel"),
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary && choices.SelectedItem is string path
            && ReferenceEquals(context, Store.CurrentScanContext) && BtnScan.IsEnabled)
            Store.ExcludePath(path);
    }
}
