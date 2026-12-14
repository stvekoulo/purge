using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using PurgeWin.Models;
using PurgeWin.ViewModels;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using Windows.UI.Core;

namespace PurgeWin.Views;

public sealed partial class MainWindow
{
    private static bool Down(VirtualKey key) =>
        Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    internal static bool ToggleRow(object? row)
    {
        switch (row)
        {
            case DevCard card when card.Item.CanSelect: card.ToggleSelection(); break;
            case CacheItem cache: cache.IsSelected = !cache.IsSelected; break;
            case DevItem dev when dev.CanSelect: dev.IsSelected = !dev.IsSelected; break;
            case LargeFileItem file when file.CanSelect: file.IsSelected = !file.IsSelected; break;
            case OneDriveFileItem cloud: cloud.IsSelected = !cloud.IsSelected; break;
            case InstalledAppItem app when app.CanUninstall: app.IsSelected = !app.IsSelected; break;
            case OrphanLeftoverItem folder: folder.IsSelected = !folder.IsSelected; break;
            case CliToolItem tool: tool.IsSelected = !tool.IsSelected; break;
            default: return false;
        }
        return true;
    }

    internal static string[] RowPaths(object? row) => row switch
    {
        CacheItem cache => [..cache.Paths],
        DevCard card => [..card.Item.Paths],
        DevItem dev => [..dev.Paths],
        LargeFileItem file => [file.FullPath],
        OneDriveFileItem cloud => [cloud.FullPath],
        InstalledAppItem app when !string.IsNullOrWhiteSpace(app.InstallLocation) => [app.InstallLocation],
        OrphanLeftoverItem folder => [folder.FullPath],
        CliToolItem tool => [tool.Path],
        _ => []
    };

    private async void OnScanListKey(object sender, KeyRoutedEventArgs e)
    {
        var store = PurgeStore.Shared;
        if (e.Handled || store.IsCleaning || store.IsScanning || Down(VirtualKey.Menu)
            || OnboardingControl.Visibility == Visibility.Visible || CelebrationControl.Visibility == Visibility.Visible) return;
        // Native ListView/GridView manages directional focus and virtualization.
        // Do not intercept keys belonging to an editor or a row action.
        var node = e.OriginalSource as DependencyObject;
        while (node != null && node is not SelectorItem)
        {
            if (node is TextBox or PasswordBox or ButtonBase or ComboBox or ContentDialog) return;
            node = VisualTreeHelper.GetParent(node);
        }
        if (node is not SelectorItem container || container.Content == null) return;
        var row = container.Content;
        if (Down(VirtualKey.Control))
        {
            if (e.Key == VirtualKey.C && RowPaths(row) is { Length: > 0 } paths)
            {
                var data = new DataPackage();
                data.SetText(string.Join(Environment.NewLine, paths));
                try { Clipboard.SetContent(data); e.Handled = true; }
                catch (System.Runtime.InteropServices.COMException ex) { App.LogCrash("Copy path", ex); }
            }
            else if (e.Key == VirtualKey.A && store.SelectedTab == AppTab.LargeFiles)
            {
                store.SelectVisibleLarge(true);
                e.Handled = true;
            }
            else if (e.Key == VirtualKey.A && store.SelectedTab == AppTab.AppCaches)
            {
                _appCachesView?.SelectVisibleCaches(true);
                e.Handled = true;
            }
            return;
        }
        if (row is DevCard { CanExpand: true } group && e.Key is VirtualKey.Left or VirtualKey.Right)
        {
            _devToolsView?.SetProjectExpanded(group, e.Key == VirtualKey.Right);
            e.Handled = true;
            return;
        }
        if (e.Key is VirtualKey.Enter or VirtualKey.X)
        {
            e.Handled = true;
            if (!e.KeyStatus.WasKeyDown) ToggleRow(row);
        }
        else if (e.Key == VirtualKey.Space && row is LargeFileItem file && _largeFilesView != null)
        {
            e.Handled = true;
            if (!e.KeyStatus.WasKeyDown) await _largeFilesView.PreviewAsync(file);
        }
    }
}
