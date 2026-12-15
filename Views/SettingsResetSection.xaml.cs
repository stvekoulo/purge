using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PurgeWin.Services;
using PurgeWin.Theme;
using PurgeWin.Utilities;
using PurgeWin.ViewModels;

namespace PurgeWin.Views;

public sealed partial class SettingsResetSection : UserControl
{
    public Func<bool>? CanReset { get; set; }

    public SettingsResetSection()
    {
        InitializeComponent();
    }

    public void SyncTexts()
    {
        TxtSecReset.Text = Loc.T("Réinitialisation et désinstallation", "Reset and uninstall");
        TxtResetTitle.Text = Loc.T("Réinitialiser Purge", "Reset Purge");
        TxtSelfUninstallDesc.Text = Loc.T(
            "Retire le démarrage automatique et le rappel planifié. Les réglages et l’historique locaux vont à la Corbeille.",
            "Removes the startup entry and scheduled reminder. Local settings and history go to the Recycle Bin.");
        BtnSelfUninstall.Content = Loc.T("Réinitialiser…", "Reset…");
        TxtRemoveTitle.Text = Loc.T("Désinstaller Purge", "Uninstall Purge");
        TxtRemoveSub.Text = Loc.T("Recherchez Purge dans les applications installées de Windows.",
            "Find Purge in Windows installed apps.");
        BtnInstalledApps.Content = Loc.T("Ouvrir les paramètres", "Open settings");
    }

    private async Task ShowFailureAsync(string message)
    {
        if (XamlRoot is null) return;
        await new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Loc.T("Action impossible", "Action failed"),
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            CloseButtonText = "OK",
        }.ShowAsync();
    }

    private async void OnInstalledAppsClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:appsfeatures"))) return;
        }
        catch (Exception ex) { App.LogCrash("Installed apps", ex); }
        await ShowFailureAsync(Loc.T("Ouvrez les paramètres Windows puis la rubrique Applications.",
            "Open Windows Settings and select Apps."));
    }

    private async void OnSelfUninstallClick(object sender, RoutedEventArgs e)
    {
        if (XamlRoot is null) return;
        var store = PurgeStore.Shared;
        bool scheduleIdle = CanReset?.Invoke() ?? true;
        if (store.IsScanning || store.IsCleaning || !scheduleIdle)
        {
            await ShowFailureAsync(Loc.T("Attendez la fin de l’opération en cours avant de réinitialiser Purge.",
                "Wait until the current operation finishes before resetting Purge."));
            return;
        }
        var dlg = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ThemeBrushes.IsDarkTheme() ? ElementTheme.Dark : ElementTheme.Light,
            Title = Loc.T("Réinitialiser Purge et quitter ?", "Reset Purge and quit?"),
            Content = new TextBlock
            {
                Text = Loc.T(
                    "Purge restera installé. Le démarrage automatique et le rappel seront retirés. Les données locales, y compris vos exclusions et votre historique, iront à la Corbeille.",
                    "Purge will remain installed. The startup entry and reminder will be removed. Local data, including your exclusions and history, will move to the Recycle Bin."),
                TextWrapping = TextWrapping.Wrap
            },
            PrimaryButtonText = Loc.T("Réinitialiser et quitter", "Reset and quit"),
            CloseButtonText = Loc.T("Annuler", "Cancel"),
            DefaultButton = ContentDialogButton.Close
        };
        if (await dlg.ShowAsync() == ContentDialogResult.Primary && !store.IsCleaning && !store.IsScanning)
        {
            SystemIntegration.UninstallPurge(removeAppData: true);
            Application.Current.Exit();
        }
    }
}
