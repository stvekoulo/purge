using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PurgeWin.Utilities;
using PurgeWin.ViewModels;

namespace PurgeWin.Views;

/// Excluding hides a folder from every scan: say so before doing it, and where to undo it.
internal static class ExcludeDialog
{
    public static async Task ShowAsync(XamlRoot? root, IReadOnlyList<string> paths)
    {
        var store = PurgeStore.Shared;
        if (root is null || paths.Count == 0 || store.IsScanning || store.IsCleaning) return;
        var context = store.CurrentScanContext;
        var choices = new ListBox { ItemsSource = paths.ToArray(), SelectedIndex = 0, MaxHeight = 250, MaxWidth = 440 };
        var body = new StackPanel { Spacing = 10, MaxWidth = 440 };
        body.Children.Add(new TextBlock
        {
            Text = Loc.T("Purge ne l’analysera plus et ne le nettoiera plus. Vous pourrez le rétablir dans Réglages. Rien n’est supprimé.",
                "Purge will no longer scan or clean it. You can bring it back in Settings. Nothing is deleted."),
            TextWrapping = TextWrapping.Wrap
        });
        body.Children.Add(choices);
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = Loc.T("Exclure ce dossier des analyses ?", "Exclude this folder from scans?"),
            Content = body,
            PrimaryButtonText = Loc.T("Exclure", "Exclude"),
            CloseButtonText = Loc.T("Annuler", "Cancel"),
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.OpenAsync() == ContentDialogResult.Primary && choices.SelectedItem is string path
            && ReferenceEquals(context, store.CurrentScanContext) && !store.IsScanning && !store.IsCleaning)
            store.ExcludePath(path);
    }
}
