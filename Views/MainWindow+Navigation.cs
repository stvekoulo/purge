using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PurgeWin.Theme;
using PurgeWin.Utilities;
using PurgeWin.ViewModels;

namespace PurgeWin.Views;

public sealed partial class MainWindow
{
    private void SyncRecap()
    {
        var history = PurgeStore.Shared.History;
        int? year = YearRecap.PromotedYear(history, DateTime.Now);
        RecapButton.Visibility = year.HasValue ? Visibility.Visible : Visibility.Collapsed;
        RecapLabel.Text = $"{year}.zip";
        ToolTipService.SetToolTip(RecapButton, Loc.T("Ouvrir le bilan annuel", "Open annual recap"));
    }

    private async void OnOpenRecap(object sender, RoutedEventArgs e)
    {
        var history = PurgeStore.Shared.History;
        if (YearRecap.PromotedYear(history, DateTime.Now) is { } year)
            await YearRecap.ShowAsync(RootGrid.XamlRoot, history, year);
    }

    private void SyncSidebarTexts()
    {
        SyncRecap();
        TxtLangBadge.Text = Loc.IsEn ? "EN" : "FR";
        ToolTipService.SetToolTip(BtnThemeToggle, Loc.T("Changer le thème clair ou sombre", "Switch between light and dark themes"));
        ToolTipService.SetToolTip(BtnLangToggle, Loc.IsEn ? "Switch to French" : "Passer en anglais");
        ToolTipService.SetToolTip(BtnOpenRecycleBin, Loc.T("Gérer la Corbeille Windows", "Manage Windows Recycle Bin"));
        AutomationProperties.SetName(BtnThemeToggle, Loc.T("Changer de thème", "Change theme"));
        AutomationProperties.SetName(BtnLangToggle, Loc.IsEn ? "Switch to French" : "Passer en anglais");
        AutomationProperties.SetName(BtnOpenRecycleBin, Loc.T("Gérer la Corbeille Windows", "Manage Windows Recycle Bin"));
        TxtNavOverview.Text = Loc.T("Vue d'ensemble", "Overview");
        TxtSecClean.Text = Loc.T("Nettoyer", "Clean");
        TxtNavCaches.Text = Loc.T("Caches d'apps", "App Caches");
        TxtNavDev.Text = Loc.T("Outils de dev", "Dev Tools");
        TxtSecReview.Text = Loc.T("Vérifier", "Review");
        TxtNavLarge.Text = Loc.T("Fichiers volumineux", "Large Files");
        TxtNavOneDrive.Text = "OneDrive";
        NavOneDrive.Visibility = PurgeStore.Shared.IsOneDriveAvailable ? Visibility.Visible : Visibility.Collapsed;
        TxtNavUninstall.Text = Loc.T("Désinstalleur", "Uninstaller");
        TxtNavOptimization.Text = Loc.T("Optimisation", "Optimization");
        TxtNavSettings.Text = Loc.T("Réglages", "Settings");
        TxtNavAbout.Text = Loc.T("À propos", "About");
        UpdateTrashSummary();
        UpdateBadges();
        UpdateLogoCleaningState();
        OnThemeUpdated();
    }

    private void UpdateTrashSummary()
    {
        var bytes = PurgeStore.Shared.TrashBytes;
        TxtTrashSummary.Text = bytes > 0
            ? Loc.T($"Corbeille · {ByteFormatter.Format(bytes)}", $"Recycle Bin · {ByteFormatter.Format(bytes)}")
            : PurgeStore.Shared.TrashItemCount > 0 ? Loc.T($"Corbeille · {PurgeStore.Shared.TrashItemCount} élément{Loc.S(PurgeStore.Shared.TrashItemCount)}", $"Recycle Bin · {PurgeStore.Shared.TrashItemCount} item{Loc.S(PurgeStore.Shared.TrashItemCount)}")
            : Loc.T("Corbeille · vide", "Recycle Bin · empty");
    }

    private void UpdateBadges()
    {
        var s = PurgeStore.Shared;
        TxtAppCachesBadge.Text = s.CacheBytes > 0 ? ByteFormatter.Format(s.CacheBytes) : "";
        TxtDevToolsBadge.Text = s.DevBytes > 0 ? ByteFormatter.Format(s.DevBytes) : "";
        TxtLargeFilesBadge.Text = s.LargeFileBytes > 0 ? ByteFormatter.Format(s.LargeFileBytes) : "";
        TxtOneDriveBadge.Text = s.OneDriveLocalBytes > 0 ? ByteFormatter.Format(s.OneDriveLocalBytes) : "";
        long uninstTotal = s.InstalledAppBytes + s.LeftoverBytes;
        TxtUninstallBadge.Text = uninstTotal > 0 ? ByteFormatter.Format(uninstTotal) : "";
        TxtOptimizationBadge.Text = s.EnabledStartupCount > 0 ? s.EnabledStartupCount.ToString() : "";
        _trayIcon?.UpdateTooltip(Loc.T(
            $"Purge · {ByteFormatter.Format(s.DiskFree)} libres",
            $"Purge · {ByteFormatter.Format(s.DiskFree)} free"));
    }

    private void UpdateActiveTabUI()
    {
        var store = PurgeStore.Shared;
        var tab = store.SelectedTab;
        UIElement target = tab switch
        {
            AppTab.Overview when store.OverviewPage == OverviewSubPage.EverythingElse => _everythingElseView ??= new(),
            AppTab.AppCaches => _appCachesView ??= new(),
            AppTab.DevTools => _devToolsView ??= new(),
            AppTab.LargeFiles => _largeFilesView ??= new(),
            AppTab.OneDrive => _oneDriveView ??= new(),
            AppTab.Uninstaller => _uninstallerView ??= new(),
            AppTab.Optimization => _optimizationView ??= new(),
            AppTab.Settings => _settingsView ??= new(),
            AppTab.About => _aboutView ??= new(),
            _ => _overviewView ??= new()
        };
        if (DetailHost.Children.Count != 1 || !ReferenceEquals(DetailHost.Children[0], target))
        {
            DetailHost.Children.Clear();
            DetailHost.Children.Add(target);
        }

        SetNavButtonActive(NavOverview, tab == AppTab.Overview);
        SetNavButtonActive(NavAppCaches, tab == AppTab.AppCaches);
        SetNavButtonActive(NavDevTools, tab == AppTab.DevTools);
        SetNavButtonActive(NavLargeFiles, tab == AppTab.LargeFiles);
        SetNavButtonActive(NavOneDrive, tab == AppTab.OneDrive);
        SetNavButtonActive(NavUninstaller, tab == AppTab.Uninstaller);
        SetNavButtonActive(NavOptimization, tab == AppTab.Optimization);
        SetNavButtonActive(NavSettings, tab == AppTab.Settings);
        SetNavButtonActive(NavAbout, tab == AppTab.About);
    }

    private void SetNavButtonActive(Button btn, bool isActive)
    {
        var activeBrush = ThemeBrushes.Get(RootGrid, "FillSecondary");
        var transparent = new SolidColorBrush(Colors.Transparent);
        btn.Background = isActive ? activeBrush : transparent;
        if (btn.Content is Grid row)
            foreach (var label in row.Children.OfType<TextBlock>().Where(t => Grid.GetColumn(t) == 1))
            {
                label.FontWeight = isActive ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Medium;
                label.Foreground = ThemeBrushes.Get(RootGrid, isActive ? "TextPrimary" : "TextSecondary");
                // The row is a grid of icon, label and badge: screen readers need its name and state.
                AutomationProperties.SetName(btn, label.Text);
                AutomationProperties.SetItemStatus(btn, isActive ? Loc.T("page affichée", "current page") : "");
            }
    }

    private void BtnThemeToggle_Click(object sender, RoutedEventArgs e)
    {
        bool currentlyDark = ThemeBrushes.IsDarkTheme(RootGrid);
        PurgeStore.Shared.SetAppearance(currentlyDark ? "light" : "dark");
    }

    private void BtnLangToggle_Click(object sender, RoutedEventArgs e) =>
        PurgeStore.Shared.SetLanguage(Loc.IsEn ? "fr" : "en");

    private void NavOverview_Click(object sender, RoutedEventArgs e) { PurgeStore.Shared.OverviewPage = OverviewSubPage.Summary; PurgeStore.Shared.SelectedTab = AppTab.Overview; }
    private void NavAppCaches_Click(object sender, RoutedEventArgs e) => PurgeStore.Shared.SelectedTab = AppTab.AppCaches;
    private void NavDevTools_Click(object sender, RoutedEventArgs e) => PurgeStore.Shared.SelectedTab = AppTab.DevTools;
    private void NavLargeFiles_Click(object sender, RoutedEventArgs e) => PurgeStore.Shared.SelectedTab = AppTab.LargeFiles;
    private void NavOneDrive_Click(object sender, RoutedEventArgs e) => PurgeStore.Shared.SelectedTab = AppTab.OneDrive;
    private void NavUninstaller_Click(object sender, RoutedEventArgs e) => PurgeStore.Shared.SelectedTab = AppTab.Uninstaller;
    private void NavOptimization_Click(object sender, RoutedEventArgs e) => PurgeStore.Shared.SelectedTab = AppTab.Optimization;
    private void NavSettings_Click(object sender, RoutedEventArgs e) => PurgeStore.Shared.SelectedTab = AppTab.Settings;
    private void NavAbout_Click(object sender, RoutedEventArgs e) => PurgeStore.Shared.SelectedTab = AppTab.About;
}
