using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PurgeWin.Models;
using PurgeWin.Utilities;
using PurgeWin.ViewModels;

namespace PurgeWin.Views;

public sealed partial class OverviewView : UserControl
{
    private PurgeStore Store => PurgeStore.Shared;

    public OverviewView()
    {
        InitializeComponent();
        _refresh = new(DispatcherQueue, UpdateUI);
        Loc.LanguageChanged += UpdateUI;
        Theme.ThemeBrushes.ThemeChanged += UpdateUI;
        // Every store change reaches this view: listen only while it is shown.
        Loaded += (_, _) => { Store.PropertyChanged += OnStoreChanged; UpdateUI(); };
        Unloaded += (_, _) => Store.PropertyChanged -= OnStoreChanged;
    }

    private readonly CoalescedRefresh _refresh;

    private void OnStoreChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => _refresh.Request();

    private void UpdateUI()
    {
        if (DispatcherQueue is { } q && !q.HasThreadAccess) { q.TryEnqueue(UpdateUI); return; }
        TxtPageTitle.Text = Loc.T("Vue d'ensemble", "Overview") + (Store.IsAllDrives ? "" : " · " + Store.ScopeTitle);
        TxtLastScan.Text = Store.LastScanText;

        BtnScanAll.IsBusy = Store.IsScanning;
        BtnScanAll.Content = Store.IsScanning
            ? Loc.T("Analyse en cours…", "Scanning…")
            : Loc.T("Tout analyser", "Scan Everything");
        BtnScanAll.IsEnabled = !Store.IsCleaning && !Store.IsScanning && Store.HasActiveDrives;

        BtnCleanSafe.IsBusy = Store.IsCleaning;
        if (Store.IsCleaning)
        {
            BtnCleanSafe.Content = Loc.T("Nettoyage en cours…", "Cleaning…");
            CleaningBanner.Visibility = Visibility.Visible;
            TxtCleaningBannerTitle.Text = Loc.T("Nettoyage en cours…", "Cleaning in progress…");
            TxtCleaningBannerSub.Text = string.IsNullOrWhiteSpace(Store.CleaningLabel)
                ? Loc.T("Suppression sécurisée vers la Corbeille…", "Safe removal to Recycle Bin…")
                : Store.CleaningLabel;
        }
        else
        {
            CleaningBanner.Visibility = Visibility.Collapsed;
            BtnCleanSafe.Content = Store.SafeBytes > 0
                ? Loc.T($"Nettoyer ce qui est sûr ({ByteFormatter.Format(Store.SafeBytes)})", $"Clean Safe Items ({ByteFormatter.Format(Store.SafeBytes)})")
                : Loc.T("Nettoyer les éléments sûrs", "Clean Safe Items");
        }
        BtnCleanSafe.IsEnabled = Store.SafeBytes > 0 && !Store.IsScanning && !Store.IsCleaning && Store.HasActiveDrives;
        if (!Store.IsCleaning && Store.AutoEmptyRecycleBin)
            BtnCleanSafe.Content = Loc.T("Nettoyer + vider la Corbeille", "Clean + empty Recycle Bin");

        TxtCachesTitle.Text = Loc.T("Caches d'applications", "App Caches");
        TxtDevTitle.Text = Loc.T("Outils de développement", "Dev Tools");
        TxtLargeTitle.Text = Loc.T("Fichiers volumineux", "Large Files");
        TxtOneDriveTitle.Text = Loc.T("OneDrive (espace local)", "OneDrive (local space)");
        TxtUninstallTitle.Text = Loc.T("Applications installées", "Installed apps");
        TxtLeftoverTitle.Text = Loc.T("Restes des applications supprimées", "Leftovers from deleted apps");
        TxtOptTitle.Text = Loc.T("Optimisation et démarrage", "Optimization & Startup");
        LargeReview.Text = UninstallReview.Text = LeftoverReview.Text = Loc.T("À vérifier", "Review first");
        TxtEverythingTitle.Text = Loc.T("Tout le reste", "Everything else");
        TxtEverythingSubtitle.Text = Loc.T("Windows, vos documents, photos et autres dossiers", "Windows, your documents, photos and other folders");
        TxtDiskUsed.Text = Loc.T($"{ByteFormatter.Format(Store.DiskUsed)} utilisés", $"{ByteFormatter.Format(Store.DiskUsed)} used");
        TxtDiskTotal.Text = Loc.T($"sur {ByteFormatter.Format(Store.DiskTotal)}", $"of {ByteFormatter.Format(Store.DiskTotal)}");
        TxtDiskFree.Text = Loc.T($"{ByteFormatter.Format(Store.DiskFree)} libres", $"{ByteFormatter.Format(Store.DiskFree)} free");

        UpdateDiskBreakdown();

        string SafeSize(long bytes) => Loc.T($"{ByteFormatter.Format(bytes)} à nettoyer sans risque",
            $"{ByteFormatter.Format(bytes)} safe to clean");
        TxtCachesSubtitle.Text = Store.CachePhase == ScanPhase.Done
            ? SafeSize(Store.CacheItems.Where(i => i.IsSafe).Sum(i => i.Bytes)) : Store.CacheSubtitle;
        TxtCachesSize.Text = ByteFormatter.Format(Store.CacheBytes);

        TxtDevSubtitle.Text = Store.DevPhase == ScanPhase.Done
            ? SafeSize(Store.DevItems.Where(i => i.IsSafe && i.Section == DevSectionKind.GlobalCache).Sum(i => i.Bytes))
            : Store.DevSubtitle;
        TxtDevSize.Text = ByteFormatter.Format(Store.DevBytes);

        TxtLargeSubtitle.Text = Store.LargeSubtitle;
        TxtLargeSize.Text = ByteFormatter.Format(Store.LargeFileBytes);

        bool hasOneDrive = Store.IsOneDriveAvailable;
        RowOneDrive.Visibility = SepOneDrive.Visibility = hasOneDrive ? Visibility.Visible : Visibility.Collapsed;
        if (hasOneDrive)
        {
            TxtOneDriveSubtitle.Text = Store.OneDriveSubtitle;
            TxtOneDriveSize.Text = ByteFormatter.Format(Store.OneDriveLocalBytes);
            TxtOneDrivePercent.Text = ByteFormatter.Percent(Store.OneDriveLocalBytes, Store.DiskTotal);
        }

        // "0 application" would be a lie before the first scan: UninstallSubtitle then tells the scan state.
        int apps = Store.InstalledApps.Count, leftovers = Store.OrphanLeftovers.Count;
        bool counted = apps + leftovers > 0 || Store.UninstallPhase == ScanPhase.Done;
        TxtUninstallSubtitle.Text = !counted ? Store.UninstallSubtitle
            : Loc.T($"{apps} application{Loc.S(apps)}", $"{apps} app{Loc.S(apps)}");
        TxtLeftoverSubtitle.Text = !counted ? Store.UninstallSubtitle
            : Loc.T($"{leftovers} dossier{Loc.S(leftovers)}", $"{leftovers} folder{Loc.S(leftovers)}");
        TxtLeftoverSize.Text = ByteFormatter.Format(Store.LeftoverBytes);
        TxtUninstallSize.Text = ByteFormatter.Format(Store.InstalledAppBytes);

        TxtOptSubtitle.Text = Store.OptimizationSubtitle;
        TxtOptBadge.Text = Store.StartupItems.Count > 0
            ? Loc.T($"{Store.EnabledStartupCount} active{Loc.S(Store.EnabledStartupCount)}", $"{Store.EnabledStartupCount} active")
            : Loc.T("Maintenance", "Maintenance");
    }

    private async void BtnScanAll_Click(object sender, RoutedEventArgs e) =>
        await Store.ScanEverythingAsync();

    private async void BtnCleanSafe_Click(object sender, RoutedEventArgs e)
    {
        if (await DeletionConfirmDialog.ConfirmSafeAsync(XamlRoot))
            await Store.CleanSafeItemsAsync();
    }

    private void RowAppCaches_Click(object sender, RoutedEventArgs e) =>
        Store.SelectedTab = AppTab.AppCaches;

    private void RowDevTools_Click(object sender, RoutedEventArgs e) =>
        Store.SelectedTab = AppTab.DevTools;

    private void RowLargeFiles_Click(object sender, RoutedEventArgs e) =>
        Store.SelectedTab = AppTab.LargeFiles;

    private void RowOneDrive_Click(object sender, RoutedEventArgs e) =>
        Store.SelectedTab = AppTab.OneDrive;

    private void RowUninstaller_Click(object sender, RoutedEventArgs e)
    {
        Store.UninstallSubTab = UninstallerSubTab.InstalledApps;
        Store.SelectedTab = AppTab.Uninstaller;
    }

    private void RowLeftovers_Click(object sender, RoutedEventArgs e)
    {
        Store.UninstallSubTab = UninstallerSubTab.Leftovers;
        Store.SelectedTab = AppTab.Uninstaller;
    }

    private void RowOptimization_Click(object sender, RoutedEventArgs e) =>
        Store.SelectedTab = AppTab.Optimization;

    private void RowEverythingElse_Click(object sender, RoutedEventArgs e) =>
        Store.OverviewPage = OverviewSubPage.EverythingElse;
}
