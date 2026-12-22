using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PurgeWin.Utilities;
using PurgeWin.ViewModels;

namespace PurgeWin.Views;

public sealed partial class SettingsView
{
    private Task ShowIntegrationFailureAsync(string message) => Dialogs.FailureAsync(XamlRoot, message);

    private void CmbStale_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || CmbStale is null || CmbStale.SelectedIndex < 0) return;
        PurgeStore.Shared.Settings.StaleProjectDays = CmbStale.SelectedIndex switch { 1 => 30, 2 => 90, 3 => 180, 4 => 365, 5 => 730, _ => 0 };
        PurgeStore.Shared.SaveSettings();
        PurgeStore.Shared.InvalidateAnalysis();
    }

    private void OnDeletedAppsToggled(object sender, RoutedEventArgs e)
    {
        if (_loading || TglDeletedApps is null) return;
        var store = PurgeStore.Shared;
        store.Settings.ReviewDeletedApps = TglDeletedApps.IsOn;
        store.SaveSettings();
        (App.CurrentWindow as MainWindow)?.ConfigureDeletedApps();
    }

    private void OnAutoUpdateToggled(object sender, RoutedEventArgs e)
    {
        if (_loading || TglAutoUpdate is null) return;
        PurgeStore.Shared.Settings.AutoCheckUpdates = TglAutoUpdate.IsOn;
        PurgeStore.Shared.SaveSettings();
    }

    private async void OnAutoEmptyChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || ChkAutoEmptyTrash is null) return;
        bool enable = ChkAutoEmptyTrash.IsChecked == true;
        if (enable && !PurgeStore.Shared.AutoEmptyRecycleBin)
        {
            ChkAutoEmptyTrash.IsEnabled = false;
            try
            {
                if (XamlRoot is null) enable = false;
                else
                {
                    var confirmation = new ContentDialog
                    {
                        XamlRoot = XamlRoot,
                        Title = Loc.T("Vider automatiquement toute la Corbeille ?", "Automatically empty the entire Recycle Bin?"),
                        Content = new TextBlock
                        {
                            Text = Loc.T("Après chaque nettoyage manuel, les éléments déjà présents dans la Corbeille des disques concernés seront aussi supprimés définitivement. Cette opération ne peut pas être annulée.",
                                "After each manual cleanup, older items already in the Recycle Bin on the affected drives will also be permanently deleted. This cannot be undone."),
                            TextWrapping = TextWrapping.Wrap,
                        },
                        PrimaryButtonText = Loc.T("Activer", "Enable"),
                        CloseButtonText = Loc.T("Annuler", "Cancel"),
                        DefaultButton = ContentDialogButton.Close,
                    };
                    enable = await confirmation.OpenAsync() == ContentDialogResult.Primary;
                }
            }
            finally { ChkAutoEmptyTrash.IsEnabled = true; }
        }
        PurgeStore.Shared.SetAutoEmptyRecycleBin(enable);
        if (ChkAutoEmptyTrash.IsChecked != enable)
        {
            _loading = true;
            ChkAutoEmptyTrash.IsChecked = enable;
            _loading = false;
        }
    }

    private async void OnAddProjectFolderClick(object sender, RoutedEventArgs e)
    {
        string? folder = null;
        try { folder = await FilePickers.FolderAsync(); }
        catch (Exception ex)
        {
            App.LogCrash("Project folder picker", ex);
            await ShowIntegrationFailureAsync(Loc.T("Impossible d’ouvrir ce dossier.", "Unable to open this folder."));
        }
        if (!string.IsNullOrEmpty(folder) && !PurgeStore.Shared.Settings.CustomProjectRoots.Contains(folder, StringComparer.OrdinalIgnoreCase))
        {
            PurgeStore.Shared.Settings.CustomProjectRoots.Add(folder);
            PurgeStore.Shared.SaveSettings();
            PurgeStore.Shared.InvalidateAnalysis();
            RefreshCustomRoots();
        }
    }

    private void OnRemoveCustomRootClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path })
        {
            PurgeStore.Shared.Settings.CustomProjectRoots.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            PurgeStore.Shared.SaveSettings();
            PurgeStore.Shared.InvalidateAnalysis();
            RefreshCustomRoots();
        }
    }

    private void OnRemoveExclusionClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path })
        {
            PurgeStore.Shared.Settings.ExcludedPaths.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            PurgeStore.Shared.SaveSettings();
            PurgeStore.Shared.InvalidateAnalysis();
            RefreshExclusions();
        }
    }

    private void OnReplayOnboardingClick(object sender, RoutedEventArgs e) =>
        ReplayOnboardingRequested?.Invoke();
}
