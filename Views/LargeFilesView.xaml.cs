using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PurgeWin.Controls;
using PurgeWin.Models;
using PurgeWin.Theme;
using PurgeWin.Utilities;
using PurgeWin.ViewModels;

namespace PurgeWin.Views;

public sealed partial class LargeFilesView : UserControl
{
    private PurgeStore Store => PurgeStore.Shared;

    public LargeFilesView()
    {
        InitializeComponent();
        FilesListView.ItemsSource = Store.FilteredLargeFiles;
        Store.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(PurgeStore.SelectedLargeSummaryText) or nameof(PurgeStore.LargePhase)
                or nameof(PurgeStore.IsScanning) or nameof(PurgeStore.IsCleaning) or nameof(PurgeStore.HasActiveDrives))
                SyncUi();
        };
        Loc.LanguageChanged += SyncUi;
        ThemeBrushes.ThemeChanged += SyncUi;
        SyncUi();
    }

    private void SyncUi()
    {
        if (DispatcherQueue is { } q && !q.HasThreadAccess) { q.TryEnqueue(SyncUi); return; }
        if (SortCombo.SelectedIndex != (int)Store.LargeSort) SortCombo.SelectedIndex = (int)Store.LargeSort;
        PageTitle.Text = Loc.T("Fichiers volumineux", "Large Files");
        SubtitleText.Text = Store.LargeCategory == LargeFileCategory.OneDrive
            ? Loc.T("Copies locales · suppression synchronisée désactivée ici", "Local copies · synced deletion disabled here")
            : Store.LargeSubtitle;

        ScanBtn.IsBusy = Store.LargePhase == ScanPhase.Scanning;
        ScanBtn.Content = Store.LargePhase == ScanPhase.Scanning
            ? Loc.T("Analyse en cours…", "Scanning…")
            : Loc.T("Analyser", "Scan");
        ScanBtn.IsEnabled = !Store.IsCleaning && !Store.IsScanning && Store.HasActiveDrives;

        FilesListView.IsEnabled = !Store.IsCleaning && Store.LargePhase != ScanPhase.Scanning;
        FoldersBtn.Content = Loc.T("Dossiers…", "Folders…");
        FoldersBtn.IsEnabled = ScanBtn.IsEnabled;
        KeepOneBtn.Content = Loc.T("Garder une copie", "Keep one of each");
        KeepOneBtn.IsEnabled = ScanBtn.IsEnabled && Store.LargeCountFor(LargeFileCategory.Duplicate) > 0;
        KeepOneBtn.Visibility = Store.LargeCategory == LargeFileCategory.Duplicate ? Visibility.Visible : Visibility.Collapsed;

        CleanSelectedBtn.IsBusy = Store.IsCleaning;
        if (Store.IsCleaning)
        {
            CleanSelectedBtn.Content = Loc.T("En cours…", "Working…");
        }
        else
        {
            CleanSelectedBtn.Content = Store.SelectedLargeCount > 0
                ? Loc.T($"Corbeille ({ByteFormatter.Format(Store.SelectedLargeBytes)})", $"Move to Recycle Bin ({ByteFormatter.Format(Store.SelectedLargeBytes)})")
                : Loc.T("Envoyer à la Corbeille", "Move to Recycle Bin");
        }
        CleanSelectedBtn.IsEnabled = Store.SelectedLargeCount > 0 && ScanBtn.IsEnabled;

        var selected = Store.SelectedLargeCount;
        var visibleSelected = Store.FilteredLargeFiles.Count(i => i.IsSelected);
        var selectable = Store.FilteredLargeFiles.Count(i => i.CanSelect);
        SelectAllCheck.Content = Loc.T("Tout sélectionner", "Select all");
        SelectAllCheck.IsEnabled = ScanBtn.IsEnabled && selectable > 0;
        SelectAllCheck.IsChecked = visibleSelected == 0 ? false : visibleSelected == selectable ? true : null;
        MoveBtn.Content = Loc.T("Déplacer…", "Move to…");
        MoveBtn.IsEnabled = ScanBtn.IsEnabled && selected > 0;
        MoveBtn.Visibility = ClearBtn.Visibility = selected > 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearBtn.IsEnabled = ScanBtn.IsEnabled;
        Hint.Set(ClearBtn, Loc.T("Tout désélectionner", "Clear selection"));
        Hint.Set(SortCombo, Loc.T("Trier par", "Sort by"));
        Hint.Set(SizeCombo, Loc.T("Taille minimale", "Minimum size"));
        Hint.Set(AgeCombo, Loc.T("Dernière modification", "Last modified"));
        SortLargest.Content = Loc.T("Plus gros", "Largest");
        SortSmallest.Content = Loc.T("Plus petits", "Smallest");
        SortNewest.Content = Loc.T("Plus récents", "Newest");
        SortOldest.Content = Loc.T("Plus anciens", "Oldest");
        SortName.Content = Loc.T("Nom", "Name");
        Size5.Content = Loc.T("Dès 5 Mo", "At least 5 MB");
        Size50.Content = Loc.T("Dès 50 Mo", "At least 50 MB");
        Size100.Content = Loc.T("Dès 100 Mo", "At least 100 MB");
        Size250.Content = Loc.T("Dès 250 Mo", "At least 250 MB");
        Size1000.Content = Loc.T("Dès 1 Go", "At least 1 GB");

        ChipAll.Content = Loc.T("Tout", "All");
        ChipVideo.Content = Loc.T("Vidéos", "Videos");
        ChipArchive.Content = "Archives";
        ChipDisk.Content = Loc.T("Images disque", "Disk Images");
        ChipVm.Content = Loc.T("Machines virtuelles", "Virtual Machines");
        ChipAi.Content = Loc.T("Modèles IA", "AI Models");
        ChipDup.Content = Loc.T("Doublons", "Duplicates");
        ChipCloud.Content = "OneDrive";
        ChipDoc.Content = "Documents";
        ChipImage.Content = "Images";
        ChipAudio.Content = "Audio";

        PurgeButton[] chips = [ChipAll, ChipVideo, ChipArchive, ChipDisk, ChipVm, ChipAi, ChipDup, ChipCloud, ChipDoc, ChipImage, ChipAudio];
        foreach (var chip in chips)
        {
            var active = Enum.TryParse<LargeFileCategory>(chip.Tag as string, out var cat) && cat == Store.LargeCategory;
            int count = Store.LargeCountFor(cat);
            chip.Content = $"{chip.Content}  {count}";
            chip.Visibility = active || count > 0 || cat == LargeFileCategory.All
                ? Visibility.Visible : Visibility.Collapsed;
            chip.Variant = active ? PurgeButtonVariant.Secondary : PurgeButtonVariant.Soft;
        }

        SearchBox.PlaceholderText = Loc.T("Rechercher un fichier…", "Search files…");
        int hidden = selected - visibleSelected;
        SelectionSummary.Text = hidden > 0
            ? Loc.T($"{hidden} hors filtre · ", $"{hidden} hidden · ") + Store.SelectedLargeSummaryText
            : Store.SelectedLargeSummaryText;
        ToolTipService.SetToolTip(SelectionSummary, SelectionSummary.Text);
        AgeAllItem.Content = Loc.T("Toutes les dates", "Any date");
        Age30Item.Content = Loc.T("Non modifié depuis 30 jours", "Not modified for 30 days");
        Age90Item.Content = Loc.T("Non modifié depuis 90 jours", "Not modified for 90 days");
        Age365Item.Content = Loc.T("Non modifié depuis un an", "Not modified for a year");

        EmptyTitle.Text = Loc.T("Aucun fichier volumineux à afficher", "No large files to display");
        EmptySubtitle.Text = Loc.T(
            "Lancez une analyse pour repérer vidéos, archives, ISO, VMs, modèles IA et doublons sur vos disques.",
            "Run a scan to find videos, archives, ISOs, VMs, AI models, and duplicates across your drives.");

        if (Store.LargeFileItems.Count > 0)
            EmptySubtitle.Text = Loc.T("Modifiez les filtres ou la recherche.", "Change the filters or search query.");
        else if (Store.LargePhase is ScanPhase.Scanning or ScanPhase.Failed)
            EmptySubtitle.Text = Store.LargeSubtitle;
        else if (Store.LargePhase == ScanPhase.Done)
            EmptySubtitle.Text = Loc.T("Aucun fichier d’au moins 5 Mo dans les dossiers analysés. « Dossiers… » permet d’en ajouter.",
                "No files of at least 5 MB in the scanned folders. Use “Folders…” to add more.");
        EmptyState.Visibility = Store.FilteredLargeFiles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        FilesListView.Visibility = Store.FilteredLargeFiles.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnKeepClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: LargeFileItem file }) Store.ChooseLargeKeeper(file);
    }

    private void OnSelectAllClick(object sender, RoutedEventArgs e) =>
        Store.SelectVisibleLarge(SelectAllCheck.IsChecked == true);

    private void OnClearClick(object sender, RoutedEventArgs e) => Store.ClearLargeSelection();

    private void OnSortChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SortCombo is null || SortCombo.SelectedIndex < 0) return;
        Store.LargeSort = (LargeSortOption)SortCombo.SelectedIndex;
        Store.ApplyLargeFilter();
    }

    private void OnScanClick(object sender, RoutedEventArgs e) => _ = Store.ScanLargeFilesAsync();
    private void OnKeepOneClick(object sender, RoutedEventArgs e) => Store.KeepOneOfEachDuplicate();

    private async void OnCleanSelectedClick(object sender, RoutedEventArgs e)
    {
        if (await DeletionConfirmDialog.ConfirmAsync(XamlRoot, () => Store.LargeFileItems
            .Where(i => i.IsSelected && i.CanSelect).Select(i =>
                new DeletionConfirmDialog.Candidate(i.Name, i.Ollama == null ? i.FullPath : string.Join(Environment.NewLine, i.Ollama.Paths), i.Bytes, SafetyLevel.Medium, Synced: i.IsOneDriveSynced))))
            await Store.CleanSelectedLargeFilesAsync();
    }

    private void OnChipClick(object sender, RoutedEventArgs e)
    {
        if (sender is PurgeButton { Tag: string tag } && Enum.TryParse<LargeFileCategory>(tag, out var cat))
        {
            Store.LargeCategory = cat;
            Store.ApplyLargeFilter();
        }
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => Hint.AfterTyping(SearchBox, text =>
    {
        Store.LargeSearchQuery = text;
        Store.ApplyLargeFilter();
    });

    private void OnSizeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SizeCombo is null) return;
        Store.LargeMinBytes = SizeCombo.SelectedIndex switch
        {
            1 => 50L * 1024 * 1024,
            2 => 100L * 1024 * 1024,
            3 => 250L * 1024 * 1024,
            4 => 1024L * 1024 * 1024,
            _ => 5L * 1024 * 1024,
        };
        Store.ApplyLargeFilter();
    }

    private void OnAgeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AgeCombo is null) return;
        Store.LargeMinAgeDays = AgeCombo.SelectedIndex switch
        {
            1 => 30,
            2 => 90,
            3 => 365,
            _ => 0,
        };
        Store.ApplyLargeFilter();
    }

    private async void OnEvictCloudClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: LargeFileItem item })
            await Store.EvictOneDriveAsync(item.FullPath);
    }

    private void OnRevealClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string p } && !string.IsNullOrEmpty(p))
            ExplorerReveal.Show(p);
    }
}
