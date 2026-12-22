using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PurgeWin.Theme;
using PurgeWin.Utilities;

namespace PurgeWin.Views;

/// Every dialog opens through here. It follows the chosen theme rather than the Windows one, and
/// a second dialog opening over the first is refused instead of closing Purge.
internal static class Dialogs
{
    public static async Task<ContentDialogResult> OpenAsync(this ContentDialog dialog)
    {
        dialog.RequestedTheme = ThemeBrushes.DialogTheme;
        try { return await dialog.ShowAsync(); }
        catch (COMException ex)
        {
            App.LogCrash("Dialog", ex);
            return ContentDialogResult.None;
        }
    }

    public static async Task NoticeAsync(XamlRoot? root, string title, string message)
    {
        if (root is null) return;
        await new ContentDialog
        {
            XamlRoot = root, Title = title, CloseButtonText = "OK",
            Content = new ScrollViewer
            {
                MaxHeight = 320, MaxWidth = 440,
                Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true }
            }
        }.OpenAsync();
    }

    public static Task FailureAsync(XamlRoot? root, string message) =>
        NoticeAsync(root, Loc.T("Action impossible", "Action failed"), message);
}
