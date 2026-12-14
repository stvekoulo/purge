using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PurgeWin.Services;
using PurgeWin.Theme;
using PurgeWin.Utilities;
using Windows.Storage.Pickers;

namespace PurgeWin.Views;

public sealed partial class LargeFilesView
{
    private async void OnFoldersClick(object sender, RoutedEventArgs e)
    {
        if (App.CurrentWindow is null || XamlRoot is null || !ScanBtn.IsEnabled) return;
        var context = Store.CurrentScanContext;
        var original = Store.Settings.CustomLargeFileRoots ?? [];
        var roots = original.ToList();
        string? warning = null;
        while (ReferenceEquals(context, Store.CurrentScanContext) && ScanBtn.IsEnabled)
        {
            var body = new StackPanel { Spacing = 8, MaxWidth = 440 };
            body.Children.Add(new TextBlock
            {
                Text = Loc.T("Les dossiers personnels sont déjà analysés. Ajoutez un dossier du périmètre actif ou décochez un ajout pour le retirer. Les fichiers restent sur le disque.",
                    "Personal folders are already scanned. Add a folder in the current scope or uncheck an extra folder to remove it. Files remain on disk."),
                TextWrapping = TextWrapping.Wrap
            });
            if (warning != null) body.Children.Add(new TextBlock
            {
                Text = warning, TextWrapping = TextWrapping.Wrap, Foreground = ThemeBrushes.Get("StatusCheckText")
            });
            var list = new StackPanel();
            foreach (var path in roots)
                list.Children.Add(new CheckBox
                {
                    Tag = path, IsChecked = true,
                    Content = new TextBlock { Text = path, TextWrapping = TextWrapping.Wrap, MaxWidth = 350 }
                });
            body.Children.Add(new ScrollViewer { MaxHeight = 220, Content = list });
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                RequestedTheme = ThemeBrushes.IsDarkTheme() ? ElementTheme.Dark : ElementTheme.Light,
                Title = Loc.T("Dossiers supplémentaires", "Extra folders"),
                Content = body,
                PrimaryButtonText = Loc.T("Appliquer", "Apply"),
                SecondaryButtonText = Loc.T("Ajouter…", "Add…"),
                CloseButtonText = Loc.T("Annuler", "Cancel"),
                DefaultButton = ContentDialogButton.Close
            };
            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.None || !ReferenceEquals(context, Store.CurrentScanContext)) return;
            roots = list.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (string)c.Tag).ToList();
            if (result == ContentDialogResult.Primary)
            {
                if (!roots.SequenceEqual(original, StringComparer.OrdinalIgnoreCase))
                    await Store.ChangeLargeFoldersAsync(roots);
                return;
            }

            warning = null;
            try
            {
                var picker = new FolderPicker();
                picker.FileTypeFilter.Add("*");
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.CurrentWindow));
                var folder = await picker.PickSingleFolderAsync();
                if (folder == null) continue;
                if (PathScope.Normalize(folder.Path) is not { } path || !LargeFileScanner.CanAddFolder(path, context.Scope))
                    warning = Loc.T("Choisissez un dossier local accessible du périmètre actif, hors des emplacements protégés ou exclus.",
                        "Choose an accessible local folder in the active scope, outside protected or excluded locations.");
                else if (!roots.Contains(path, StringComparer.OrdinalIgnoreCase)) roots.Add(path);
            }
            catch (Exception ex)
            {
                App.LogCrash("Large files folder picker", ex);
                warning = Loc.T("Impossible d’ouvrir ce dossier.", "Unable to open this folder.");
            }
        }
    }
}
