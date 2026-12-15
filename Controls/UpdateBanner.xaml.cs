using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PurgeWin.Services;
using PurgeWin.Utilities;
using PurgeWin.Views;

namespace PurgeWin.Controls;

public sealed partial class UpdateBanner : UserControl
{
    private string? _dismissedUpdate;

    public UpdateBanner()
    {
        InitializeComponent();
    }

    public void Refresh()
    {
        var state = UpdateService.Shared.State;
        var text = UpdatePresentation.From(state);
        bool show = state.HasUpdate && (_dismissedUpdate != state.Info?.LatestVersion
            || state.Stage is UpdateStage.Downloading or UpdateStage.Verifying or UpdateStage.Installing);
        Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        TxtUpdateBannerTitle.Text = text.Title;
        TxtUpdateBannerDesc.Text = text.Detail;
        IconUpdateBanner.Glyph = text.Glyph;
        BtnBannerDownload.Content = text.Action;
        BtnBannerDownload.IsEnabled = UpdatePresentation.CanAct(state);
        BtnBannerDownload.IsBusy = state.IsBusy;
        BtnBannerCancel.Visibility = state.Stage == UpdateStage.Downloading ? Visibility.Visible : Visibility.Collapsed;
        BtnBannerCancel.Content = Loc.T("Annuler", "Cancel");
        BtnBannerDismiss.Visibility = state.IsBusy ? Visibility.Collapsed : Visibility.Visible;
        UpdateDownloadProgress.Visibility = state.Stage is UpdateStage.Downloading or UpdateStage.Verifying
            ? Visibility.Visible : Visibility.Collapsed;
        UpdateDownloadProgress.IsIndeterminate = state.Stage == UpdateStage.Verifying;
        UpdateDownloadProgress.Value = state.Percent;
        AutomationProperties.SetName(UpdateDownloadProgress, Loc.T("Progression du téléchargement", "Download progress"));
        ToolTipService.SetToolTip(BtnBannerDismiss, Loc.T("Masquer la notification", "Dismiss notification"));
        AutomationProperties.SetName(BtnBannerDismiss, Loc.T("Masquer la notification de mise à jour", "Dismiss update notification"));
    }

    private async void BtnBannerDownload_Click(object sender, RoutedEventArgs e) => await UpdatePresentation.ActAsync();
    private void BtnBannerCancel_Click(object sender, RoutedEventArgs e) => UpdateService.Shared.CancelDownload();

    private void BtnBannerDismiss_Click(object sender, RoutedEventArgs e)
    {
        _dismissedUpdate = UpdateService.Shared.State.Info?.LatestVersion;
        Refresh();
    }
}
