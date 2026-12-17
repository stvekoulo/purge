using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using PurgeWin.Models;
using PurgeWin.Services;
using PurgeWin.Utilities;
using Windows.Storage;
using Windows.Storage.FileProperties;

namespace PurgeWin.Views;

public sealed partial class LargeFilesView
{
    private async void OnPreviewClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: LargeFileItem file }) await PreviewAsync(file);
    }

    internal async Task PreviewAsync(LargeFileItem file)
    {
        if (XamlRoot == null || Store.IsCleaning) return;
        var context = Store.CurrentScanContext;
        var panel = new StackPanel { Spacing = 10 };
        var path = file.FullPath;
        try
        {
            if (file.Category is LargeFileCategory.Image or LargeFileCategory.Video &&
                context.Scope.Allows(path) && File.Exists(path) && ScanFiles.IsLocal(File.GetAttributes(path))
                && !PathExpander.IsReparsePoint(path) && !PathExpander.HasReparsePointAncestor(path))
            {
                var local = await StorageFile.GetFileFromPathAsync(path);
                using var thumbnail = await local.GetThumbnailAsync(ThumbnailMode.SingleItem, 768,
                    ThumbnailOptions.ResizeThumbnail);
                if (thumbnail?.Type == ThumbnailType.Image)
                {
                    var bitmap = new BitmapImage();
                    await bitmap.SetSourceAsync(thumbnail);
                    panel.Children.Add(new Image { Source = bitmap, MaxHeight = 280 });
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
            or System.Runtime.InteropServices.COMException) { /* Metadata remains available. */ }
        if (XamlRoot == null || !ReferenceEquals(context, Store.CurrentScanContext)) return;
        foreach (var line in new[] { file.Name, file.SizeText + " · " + file.LastModified.ToString("g", Loc.Culture),
            file.SpecialExplanation, file.FullPath })
            if (!string.IsNullOrWhiteSpace(line))
                panel.Children.Add(new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = Loc.T("Aperçu", "Preview"),
            Content = new ScrollViewer { Content = panel, MaxHeight = 420 },
            PrimaryButtonText = Loc.T("Afficher dans l’Explorateur", "Show in Explorer"),
            CloseButtonText = Loc.T("Fermer", "Close")
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) ExplorerReveal.Show(path);
    }
}
