using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using PurgeWin.Models;
using PurgeWin.Controls;
using PurgeWin.Theme;
using PurgeWin.Utilities;
using PurgeWin.ViewModels;

namespace PurgeWin.Views;

public sealed partial class OneDriveView : UserControl
{
    private PurgeStore Store => PurgeStore.Shared;

    public OneDriveView()
    {
        InitializeComponent();
        FilesListView.ItemsSource = Store.FilteredOneDriveItems;
        Store.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(PurgeStore.OneDriveSubtitle) or nameof(PurgeStore.IsCleaning)
                or nameof(PurgeStore.IsScanning) or nameof(PurgeStore.HasActiveDrives) or nameof(PurgeStore.OneDrivePhase))
                SyncUi();
        };
        Loc.LanguageChanged += SyncUi;
        ThemeBrushes.ThemeChanged += SyncUi;
        SyncUi();
    }

    private void SyncUi()
    {
        if (DispatcherQueue is { } q && !q.HasThreadAccess) { q.TryEnqueue(SyncUi); return; }
        PageTitle.Text = "OneDrive";
        SubtitleText.Text = Store.OneDriveSubtitle;

        ScanBtn.IsBusy = Store.OneDrivePhase == ScanPhase.Scanning;
        ScanBtn.Content = Store.OneDrivePhase == ScanPhase.Scanning
            ? Loc.T("Analyse en cours...", "Scanning...")
            : Loc.T("Analyser", "Scan");
        ScanBtn.IsEnabled = !Store.IsCleaning && !Store.IsScanning && Store.HasActiveDrives;

        EvictSelectedBtn.Content = Store.SelectedOneDriveLocalCount > 0
            ? Loc.T($"Libérer ({ByteFormatter.Format(Store.SelectedOneDriveLocalBytes)})",
                    $"Free up ({ByteFormatter.Format(Store.SelectedOneDriveLocalBytes)})")
            : Loc.T("Libérer l'espace local", "Free up local space");
        EvictSelectedBtn.IsEnabled = Store.SelectedOneDriveLocalCount > 0 && ScanBtn.IsEnabled;

        CleanSelectedBtn.IsBusy = Store.IsCleaning;
        CleanSelectedBtn.Content = Store.IsCleaning
            ? Loc.T("Traitement...", "Processing...")
            : Store.SelectedOneDriveCount > 0
                ? Loc.T($"Corbeille ({ByteFormatter.Format(Store.SelectedOneDriveBytes)})",
                        $"Move to Recycle Bin ({ByteFormatter.Format(Store.SelectedOneDriveBytes)})")
                : Loc.T("Envoyer à la Corbeille", "Move to Recycle Bin");
        CleanSelectedBtn.IsEnabled = Store.SelectedOneDriveCount > 0 && ScanBtn.IsEnabled;
        FilesListView.IsEnabled = ScanBtn.IsEnabled;
        SelectAllCheck.IsEnabled = ScanBtn.IsEnabled && Store.FilteredOneDriveItems.Count > 0;
        ToolTipService.SetToolTip(EvictSelectedBtn, Loc.T("Conserver les fichiers en ligne. Les fichiers épinglés ou modifiés depuis moins de cinq minutes restent sur ce PC.",
            "Keep files online. Pinned files and files modified in the last five minutes stay on this PC."));

        void SetChip(PurgeButton chip, OneDriveFilter filter, string title, int count, long bytes)
        {
            chip.Content = $"{title}  {count}";
            chip.Variant = Store.OneDriveStateFilter == filter ? PurgeButtonVariant.Secondary : PurgeButtonVariant.Soft;
            ToolTipService.SetToolTip(chip, $"{title} · {ByteFormatter.Format(bytes)}");
        }
        SetChip(CardAll, OneDriveFilter.All, Loc.T("Tout", "All"), Store.OneDriveItems.Count, Store.OneDriveTotalBytes);
        SetChip(CardLocal, OneDriveFilter.Local, Loc.T("Sur ce PC", "On this PC"), Store.OneDriveLocalCount, Store.OneDriveLocalBytes);
        SetChip(CardCloud, OneDriveFilter.CloudOnly, Loc.T("En ligne", "Online-only"), Store.OneDriveCloudOnlyCount, Store.OneDriveCloudOnlyBytes);
        SetChip(CardPinned, OneDriveFilter.Pinned, Loc.T("Épinglés", "Pinned"), Store.OneDrivePinnedCount, Store.OneDrivePinnedBytes);

        UpdateStorageBar();

        SelectAllCheck.Content = Loc.T("Tout sélectionner", "Select all");
        SelectAllCheck.IsChecked = Store.IsAllOneDriveSelected;
        SearchBox.PlaceholderText = Loc.T("Rechercher un fichier...", "Search files...");
        int hidden = Store.SelectedOneDriveCount - Store.FilteredOneDriveItems.Count(i => i.IsSelected);
        SelectionSummary.Text = hidden > 0 ? Loc.T($"{hidden} hors filtre · ", $"{hidden} hidden · ") + Store.SelectedOneDriveSummaryText
            : Store.SelectedOneDriveSummaryText;
        ToolTipService.SetToolTip(SelectionSummary, SelectionSummary.Text);

        SortSizeItem.Content = Loc.T("Plus gros", "Largest");
        SortDateItem.Content = Loc.T("Plus récents", "Newest");
        SortNameItem.Content = Loc.T("Nom", "Name");

        EmptyTitle.Text = Loc.T("Aucun fichier OneDrive dans cette vue", "No OneDrive files in this view");
        EmptySubtitle.Text = Loc.T(
            "Sélectionnez un autre filtre ci-dessus ou lancez une analyse OneDrive.",
            "Choose another filter or scan OneDrive.");

        if (Store.OneDriveItems.Count == 0)
        {
            EmptyTitle.Text = Store.OneDriveSubtitle;
            EmptySubtitle.Text = Store.IsOneDriveAvailable
                ? Loc.T("Seuls les fichiers d’au moins 1 Mo sont affichés.", "Only files of at least 1 MB appear here.")
                : Loc.T("Aucun dossier OneDrive local détecté.", "No local OneDrive folder detected.");
        }
        EmptyState.Visibility = Store.FilteredOneDriveItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        FilesListView.Visibility = Store.FilteredOneDriveItems.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateStorageBar()
    {
        double total = Math.Max(1, Store.OneDriveTotalBytes);
        double localOnly = Math.Max(0, Store.OneDriveLocalBytes - Store.OneDrivePinnedBytes);
        double pinned = Math.Max(0, Store.OneDrivePinnedBytes);
        double cloud = Math.Max(0, Store.OneDriveCloudOnlyBytes);

        SpaceBar.Visibility = Store.OneDriveTotalBytes > 0 ? Visibility.Visible : Visibility.Collapsed;
        ToolTipService.SetToolTip(SpaceBar, Loc.T(
            $"Local non épinglé · {ByteFormatter.Format((long)localOnly)}   Épinglé · {ByteFormatter.Format((long)pinned)}   En ligne · {ByteFormatter.Format((long)cloud)}",
            $"Local unpinned · {ByteFormatter.Format((long)localOnly)}   Pinned · {ByteFormatter.Format((long)pinned)}   Online-only · {ByteFormatter.Format((long)cloud)}"));
        ColBarLocal.Width = new GridLength(localOnly / total, GridUnitType.Star);
        ColBarPinned.Width = new GridLength(pinned / total, GridUnitType.Star);
        ColBarCloud.Width = new GridLength(cloud / total, GridUnitType.Star);
    }

    private void OnScanClick(object sender, RoutedEventArgs e) => _ = Store.ScanOneDriveAsync();

    private async void OnEvictSelectedClick(object sender, RoutedEventArgs e) =>
        await FreeLocalSpaceAsync(null);

    private async Task FreeLocalSpaceAsync(OneDriveFileItem? item)
    {
        var context = Store.CurrentScanContext;
        OneDriveFileItem[] targets = item is null ? Store.OneDriveItems.Where(i => i.IsSelected && i.CanEvictLocalCopy).ToArray() : [item];
        if (targets.Length == 0 || XamlRoot is null || !ScanBtn.IsEnabled) return;
        if (targets.Length > 1 || (item is null && !Store.FilteredOneDriveItems.Contains(targets[0])))
        {
            var confirm = new ContentDialog
            {
                XamlRoot = XamlRoot,
                RequestedTheme = ThemeBrushes.IsDarkTheme() ? ElementTheme.Dark : ElementTheme.Light,
                Title = Loc.T("Conserver uniquement en ligne ?", "Keep online only?"),
                Content = new ScrollViewer { MaxHeight = 320, Content = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    Text = Loc.T("Ces fichiers resteront dans OneDrive. Une connexion sera nécessaire pour les télécharger à nouveau.",
                        "These files will stay in OneDrive. An internet connection will be needed to download them again.")
                        + "\n\n" + string.Join("\n", targets.Select(i => i.FullPath))
                } },
                PrimaryButtonText = Loc.T("Libérer l’espace", "Free up space"),
                CloseButtonText = Loc.T("Annuler", "Cancel"),
                DefaultButton = ContentDialogButton.Close
            };
            if (await confirm.ShowAsync() != ContentDialogResult.Primary || !ReferenceEquals(context, Store.CurrentScanContext)
                || !targets.SequenceEqual(Store.OneDriveItems.Where(i => i.IsSelected && i.CanEvictLocalCopy))) return;
        }
        int evicted = await Store.EvictOneDriveAsync(item?.FullPath);
        if (evicted < targets.Length && XamlRoot != null && ReferenceEquals(context, Store.CurrentScanContext))
            await new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "OneDrive",
                Content = Loc.T($"{evicted} sur {targets.Length} en ligne uniquement. Vérifiez la synchronisation OneDrive et les fichiers ouverts.",
                    $"{evicted} of {targets.Length} are online only. Check OneDrive synchronization and open files."),
                CloseButtonText = "OK"
            }.ShowAsync();
    }

    private async void OnCleanSelectedClick(object sender, RoutedEventArgs e)
    {
        if (await DeletionConfirmDialog.ConfirmAsync(XamlRoot, () => Store.OneDriveItems
            .Where(i => i.IsSelected).Select(i =>
                new DeletionConfirmDialog.Candidate(i.Name, i.FullPath, i.Bytes, SafetyLevel.Medium, Synced: true))))
            await Store.CleanSelectedOneDriveAsync();
    }

    private void OnFilterCardClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && Enum.TryParse<OneDriveFilter>(tag, out var filter))
        {
            Store.OneDriveStateFilter = filter;
            Store.ApplyOneDriveFilter();
        }
    }

    private void OnSelectAllClick(object sender, RoutedEventArgs e) =>
        Store.SelectAllOneDrive(Store.IsAllOneDriveSelected != true);

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => Hint.AfterTyping(SearchBox, text =>
    {
        Store.OneDriveSearchQuery = text;
        Store.ApplyOneDriveFilter();
    });

    private void OnSortChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SortCombo is null) return;
        Store.OneDriveSort = SortCombo.SelectedIndex switch
        {
            1 => SortOrder.DateModified,
            2 => SortOrder.Name,
            _ => SortOrder.Largest,
        };
        Store.ApplyOneDriveFilter();
    }

    private async void OnEvictItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: OneDriveFileItem item })
            await FreeLocalSpaceAsync(item);
    }

    private void OnRevealClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string p } && !string.IsNullOrEmpty(p))
            ExplorerReveal.Show(p);
    }

    private void OnRowPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Border border)
            border.BorderBrush = ThemeBrushes.Get(this, "BorderStrong");
    }

    private void OnRowPointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Border border)
            border.BorderBrush = ThemeBrushes.Get(this, "Hairline");
    }
}
