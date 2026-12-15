using Microsoft.UI.Xaml;
using PurgeWin.Services;
using PurgeWin.Utilities;
using PurgeWin.ViewModels;

namespace PurgeWin.Views;

public sealed partial class MainWindow
{
    private void InitializeUpdateDetection()
    {
        UpdateService.Shared.StateChanged += OnUpdateStateChanged;
        Loc.LanguageChanged += RefreshUpdateUI;
        Closed += (_, _) =>
        {
            UpdateService.Shared.StateChanged -= OnUpdateStateChanged;
            Loc.LanguageChanged -= RefreshUpdateUI;
        };
        RefreshUpdateUI();
        if (PurgeStore.Shared.Settings.AutoCheckUpdates) _ = CheckUpdatesAfterLaunchAsync();
    }

    private static async Task CheckUpdatesAfterLaunchAsync()
    {
        await Task.Delay(2500);
        await UpdateService.Shared.CheckAsync();
    }

    private void OnUpdateStateChanged(UpdateState state) => DispatcherQueue.TryEnqueue(RefreshUpdateUI);

    private void RefreshUpdateUI()
    {
        var state = UpdateService.Shared.State;
        BadgeNavAboutUpdate.Visibility = state.HasUpdate ? Visibility.Visible : Visibility.Collapsed;
        UpdateBanner.Refresh();
    }
}
