using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PurgeWin.Controls;
using PurgeWin.Models;
using PurgeWin.Theme;
using PurgeWin.Utilities;
using PurgeWin.ViewModels;

namespace PurgeWin.Views;

public sealed partial class DevToolsView : UserControl
{
    private PurgeStore Store => PurgeStore.Shared;
    private readonly BulkObservableCollection<DevCard> _cards = [];
    private readonly HashSet<string> _expanded = new(StringComparer.OrdinalIgnoreCase);
    private DevItem[] _visible = [];
    private SortOrder? _sort;
    private readonly CoalescedRefresh _refresh;

    public DevToolsView()
    {
        InitializeComponent();
        _refresh = new(DispatcherQueue, SyncUi);
        DevListView.ItemsSource = _cards;
        SyncUi();
        Loaded += (_, _) =>
        {
            Store.FilteredDevItems.CollectionChanged += OnItemsChanged;
            Store.PropertyChanged += OnStoreChanged;
            Loc.LanguageChanged += RefreshLanguage;
            ThemeBrushes.ThemeChanged += OnThemeChanged;
            RefreshCards();
            SyncUi();
        };
        Unloaded += (_, _) =>
        {
            Store.FilteredDevItems.CollectionChanged -= OnItemsChanged;
            Store.PropertyChanged -= OnStoreChanged;
            Loc.LanguageChanged -= RefreshLanguage;
            ThemeBrushes.ThemeChanged -= OnThemeChanged;
            ReleaseCards();
        };
    }

    private void OnStoreChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => _refresh.Request();
    private void OnItemsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) =>
        RefreshCards();

    private void OnThemeChanged()
    {
        _sort = null; // badges hold the colours of the previous theme
        RefreshCards();
        SyncUi();
    }

    private void ReleaseCards()
    {
        foreach (var card in _cards) card.Dispose();
        _cards.Clear();
        _visible = [];
        _sort = null;
    }

    private void RefreshLanguage()
    {
        foreach (var card in _cards) card.RefreshLanguage();
        SyncUi();
    }

    private void RefreshCards()
    {
        if (_sort == Store.DevSort && _visible.SequenceEqual(Store.FilteredDevItems)) return;
        foreach (var card in _cards) card.Dispose();
        _visible = Store.FilteredDevItems.ToArray();
        _sort = Store.DevSort;
        var groups = _visible.GroupBy(item => item.ProjectRoot ?? item.Id, StringComparer.OrdinalIgnoreCase)
            .Select(group => new DevCard(group.ToArray(), _expanded.Contains(group.Key)));
        _cards.ReplaceAll(_sort switch
        {
            SortOrder.Name => groups.OrderBy(g => g.Item.Title, StringComparer.CurrentCultureIgnoreCase),
            SortOrder.DateModified => groups.OrderByDescending(g => g.Item.LastModified),
            _ => groups.OrderByDescending(g => g.Item.Bytes)
        });
    }

    private void OnCardClick(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: DevCard card } check && _cards.Contains(card))
        {
            if (!Store.IsCleaning && !Store.IsScanning) card.ToggleSelection();
            check.IsChecked = card.Checked;
        }
    }

    private void OnExpandClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: DevCard card } || !_cards.Contains(card)
            || card.Item.ProjectRoot is not { } root) return;
        SetProjectExpanded(card, card.Children.Length == 0);
    }

    internal void SetProjectExpanded(DevCard card, bool expanded)
    {
        if (card.Item.ProjectRoot is not { } root || !_cards.Contains(card)) return;
        if (expanded) _expanded.Add(root); else _expanded.Remove(root);
        card.SetExpanded(expanded);
    }

    private void SyncUi()
    {
        if (DispatcherQueue is { } q && !q.HasThreadAccess) { q.TryEnqueue(SyncUi); return; }
        PageTitle.Text = Loc.T("Outils de dev", "Dev Tools");
        SubtitleText.Text = Store.DevFilter == DevSectionFilter.ToolVersion
            ? Loc.T("Versions antérieures en lecture seule. Gérez-les depuis leur outil d’installation.",
                "Older versions are read-only. Manage them with their installer.")
            : Store.DevSubtitle;

        ScanBtn.IsBusy = Store.DevPhase == ScanPhase.Scanning;
        ScanBtn.Content = Store.DevPhase == ScanPhase.Scanning
            ? Loc.T("Analyse en cours…", "Scanning…")
            : Loc.T("Analyser", "Scan");
        ScanBtn.IsEnabled = !Store.IsCleaning && !Store.IsScanning && Store.HasActiveDrives;

        CleanSelectedBtn.IsBusy = Store.IsCleaning;
        if (Store.IsCleaning)
        {
            CleanSelectedBtn.Content = Loc.T("Nettoyage en cours…", "Cleaning…");
        }
        else
        {
            CleanSelectedBtn.Content = Store.SelectedDevCount > 0
                ? Loc.T($"Nettoyer ({ByteFormatter.Format(Store.SelectedDevBytes)})", $"Clean ({ByteFormatter.Format(Store.SelectedDevBytes)})")
                : Loc.T("Nettoyer la sélection", "Clean Selected");
        }
        CleanSelectedBtn.IsEnabled = Store.SelectedDevCount > 0 && ScanBtn.IsEnabled;
        DevListView.IsEnabled = !Store.IsCleaning && Store.DevPhase != ScanPhase.Scanning;

        AllSections.Content = Loc.T("Toutes les sections", "All sections");
        var section = Store.DevSectionItems().ToList();
        int safe = section.Count(i => i.IsSafe);
        FilterAllBtn.Content = Loc.T($"Tout  {section.Count}", $"All  {section.Count}");
        FilterSafeBtn.Content = $"{Loc.T("Sûr à nettoyer", "Safe to clean")}  {safe}";
        FilterCheckBtn.Content = Loc.T($"À vérifier  {section.Count - safe}", $"Check First  {section.Count - safe}");
        FilterGlobalBtn.Content = Loc.T("Caches globaux", "Global Caches");
        FilterProjectsBtn.Content = Loc.T("Projets de dev", "Dev Projects");
        FilterAvdBtn.Content = Loc.T("Émulateurs Android", "Android Emulators");
        FilterWorktreesBtn.Content = Loc.T("Worktrees IA", "AI Worktrees");
        FilterVersionsBtn.Content = "Versions";

        PurgeButtonVariant StyleFor(SafetyFilter filter) => Store.DevSafety == filter
            ? PurgeButtonVariant.Secondary : PurgeButtonVariant.Soft;
        FilterAllBtn.Variant = StyleFor(SafetyFilter.All);
        FilterSafeBtn.Variant = StyleFor(SafetyFilter.Safe);
        FilterCheckBtn.Variant = StyleFor(SafetyFilter.CheckFirst);

        SelectAllCheck.Content = Loc.T("Sélectionner les éléments sûrs", "Select safe items");
        var selectable = Store.FilteredDevItems.Where(i => i.CanSelect && i.IsSafe);
        SelectAllCheck.Visibility = selectable.Any() ? Visibility.Visible : Visibility.Collapsed;
        SelectAllCheck.IsEnabled = ScanBtn.IsEnabled && selectable.Any();
        SelectAllCheck.IsChecked = !selectable.Any(i => i.IsSelected) ? false : selectable.All(i => i.IsSelected) ? true : null;
        SelectionSummary.Text = Store.SelectedDevSummaryText;
        Hint.Set(SortCombo, Loc.T("Trier par", "Sort by"));
        Hint.Set(SectionPicker, Loc.T("Type d’élément", "Item type"));
        SortLargestItem.Content = Loc.T("Plus gros", "Largest");
        SortNameItem.Content = Loc.T("Nom", "Name");
        SortDateItem.Content = Loc.T("Plus récents", "Newest");

        (EmptyTitle.Text, EmptySubtitle.Text) = Store.DevPhase switch
        {
            ScanPhase.Scanning => (Loc.T("Analyse en cours…", "Scanning…"), ""),
            ScanPhase.Failed => (Loc.T("Analyse interrompue", "Scan interrupted"), Loc.T("Relancez l’analyse.", "Run the scan again.")),
            ScanPhase.Done => (Loc.T("Aucun élément dans cette catégorie", "No items in this category"),
                Store.DevFilter == DevSectionFilter.ToolVersion
                    ? Loc.T("Versions recherchées dans nvm, pyenv-win et le SDK Android.", "Checked nvm, pyenv-win and Android SDK versions.")
                    : Loc.T("Vous pouvez ajouter des dossiers de projets dans les réglages.", "Add project folders in Settings.")),
            _ => (Loc.T("Outils et projets de développement", "Developer tools and projects"),
                Loc.T("Lancez une analyse pour repérer les caches, les builds et les anciennes versions.",
                    "Scan for caches, build folders and older versions."))
        };

        EmptyState.Visibility = Store.FilteredDevItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        DevListView.Visibility = Store.FilteredDevItems.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnScanClick(object sender, RoutedEventArgs e) => _ = Store.ScanDevToolsAsync();

    private async void OnCleanSelectedClick(object sender, RoutedEventArgs e)
    {
        if (await DeletionConfirmDialog.ConfirmAsync(XamlRoot, () => Store.DevItems
            .Where(i => i.CanSelect && i.IsSelected).Select(DeletionConfirmDialog.Dev)))
            await Store.CleanSelectedDevAsync();
    }

    private void OnFilterAllClick(object sender, RoutedEventArgs e) => Filter(SafetyFilter.All);
    private void OnFilterSafeClick(object sender, RoutedEventArgs e) => Filter(SafetyFilter.Safe);
    private void OnFilterCheckClick(object sender, RoutedEventArgs e) => Filter(SafetyFilter.CheckFirst);
    private void Filter(SafetyFilter filter)
    {
        Store.DevSafety = filter;
        Store.ApplyDevFilter();
    }

    private void OnSectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SectionPicker == null || SectionPicker.SelectedIndex < 0) return;
        Store.DevFilter = (DevSectionFilter)SectionPicker.SelectedIndex;
        Store.ApplyDevFilter();
    }

    private void OnSelectAllClick(object sender, RoutedEventArgs e)
    {
        bool selected = SelectAllCheck.IsChecked == true;
        foreach (var item in Store.FilteredDevItems.Where(i => i.IsSafe && i.CanSelect))
            item.IsSelected = selected;
    }

    private void OnSortChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SortCombo is null) return;
        Store.DevSort = SortCombo.SelectedIndex switch
        {
            1 => SortOrder.Name,
            2 => SortOrder.DateModified,
            _ => SortOrder.Largest,
        };
        Store.ApplyDevFilter();
    }

    private void OnRevealItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string p } && !string.IsNullOrEmpty(p))
            ExplorerReveal.Show(p);
    }

    private async void OnExcludeItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string p } && !string.IsNullOrEmpty(p))
            await ExcludeDialog.ShowAsync(XamlRoot, [p]);
    }
}
