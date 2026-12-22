using Microsoft.UI.Xaml.Input;
using PurgeWin.ViewModels;

namespace PurgeWin.Views;

public sealed partial class MainWindow
{
    private void OnRootGridKeyDown(object sender, KeyRoutedEventArgs args)
    {
        // Nothing behind the welcome or result screens may react.
        if (OnboardingControl.Visibility == Microsoft.UI.Xaml.Visibility.Visible
            || CelebrationControl.Visibility == Microsoft.UI.Xaml.Visibility.Visible) return;
        if (args.Key == Windows.System.VirtualKey.F5)
        {
            args.Handled = true;
            TriggerCurrentTabScan();
            return;
        }
        var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control);
        if (!ctrl.HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down)) return;

        var shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift);
        bool isShift = shift.HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

        var store = PurgeStore.Shared;
        var alt = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Menu);
        // AltGr is reported as Ctrl+Alt: typing "#" or "~" in a search box is not a shortcut.
        if (alt.HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down)
            && args.OriginalSource is Microsoft.UI.Xaml.Controls.TextBox) return;
        if (alt.HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down) &&
            args.Key is >= Windows.System.VirtualKey.Number1 and <= Windows.System.VirtualKey.Number3)
        {
            var filter = args.Key switch
            {
                Windows.System.VirtualKey.Number2 => SafetyFilter.Safe,
                Windows.System.VirtualKey.Number3 => SafetyFilter.CheckFirst,
                _ => SafetyFilter.All
            };
            if (store.SelectedTab == AppTab.DevTools)
            {
                store.DevSafety = filter;
                store.ApplyDevFilter();
            }
            else
            {
                store.CurrentFilter = filter;
                store.SelectedTab = AppTab.AppCaches;
                store.ApplyFilter();
            }
            args.Handled = true;
            return;
        }
        switch (args.Key)
        {
            case Windows.System.VirtualKey.F:
                if (DetailHost.Children.FirstOrDefault() is Microsoft.UI.Xaml.FrameworkElement view
                    && (view.FindName("SearchBox") ?? view.FindName("FolderSearch")) is Microsoft.UI.Xaml.Controls.TextBox box)
                {
                    box.Focus(Microsoft.UI.Xaml.FocusState.Keyboard);
                    box.SelectAll();
                    args.Handled = true;
                }
                break;
            case (Windows.System.VirtualKey)0xBC: // VK_OEM_COMMA
                store.SelectedTab = AppTab.Settings;
                args.Handled = true;
                break;
            case Windows.System.VirtualKey.R:
                args.Handled = true;
                if (isShift)
                    _ = PurgeStore.Shared.ScanEverythingAsync();
                else
                    TriggerCurrentTabScan();
                break;
            case Windows.System.VirtualKey.Number1:
                args.Handled = true;
                store.OverviewPage = OverviewSubPage.Summary;
                store.SelectedTab = AppTab.Overview;
                break;
            case Windows.System.VirtualKey.Number2:
                args.Handled = true;
                PurgeStore.Shared.SelectedTab = AppTab.AppCaches;
                break;
            case Windows.System.VirtualKey.Number3:
                args.Handled = true;
                PurgeStore.Shared.SelectedTab = AppTab.DevTools;
                break;
            case Windows.System.VirtualKey.Number4:
                args.Handled = true;
                PurgeStore.Shared.SelectedTab = AppTab.LargeFiles;
                break;
            case Windows.System.VirtualKey.Number5:
                args.Handled = true;
                PurgeStore.Shared.SelectedTab = AppTab.Uninstaller;
                break;
            case Windows.System.VirtualKey.Number6:
                args.Handled = true;
                store.SelectedTab = AppTab.Optimization;
                break;
            case Windows.System.VirtualKey.Number7 when store.IsOneDriveAvailable:
                args.Handled = true;
                store.SelectedTab = AppTab.OneDrive;
                break;
        }
    }

    private void TriggerCurrentTabScan()
    {
        var s = PurgeStore.Shared;
        _ = s.SelectedTab switch
        {
            AppTab.Overview when s.OverviewPage == OverviewSubPage.EverythingElse => _everythingElseView?.RefreshCurrentFolderAsync() ?? s.ScanEverythingElseAsync(),
            AppTab.AppCaches => s.ScanAppCachesAsync(),
            AppTab.DevTools => s.ScanDevToolsAsync(),
            AppTab.LargeFiles => s.ScanLargeFilesAsync(),
            AppTab.OneDrive => s.ScanOneDriveAsync(),
            AppTab.Optimization => s.ScanOptimizationAsync(),
            AppTab.Uninstaller => s.ScanUninstallerAsync(),
            _ => s.ScanEverythingAsync(),
        };
    }
}
