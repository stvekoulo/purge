using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PurgeWin.Models;
using PurgeWin.Theme;
using PurgeWin.Utilities;
using PurgeWin.ViewModels;

namespace PurgeWin.Views;

public static class UninstallReviewDialog
{
    public static Task<bool> ShowAsync(XamlRoot root, InstalledAppItem app, PurgeStore store) =>
        ShowBatchAsync(root, [app], store);

    public static async Task<bool> ShowBatchAsync(
        XamlRoot root, IReadOnlyList<InstalledAppItem> apps, PurgeStore store)
    {
        if (root == null || apps.Count == 0 || store.IsScanning || store.IsCleaning) return false;
        var context = store.CurrentScanContext;
        var panel = new StackPanel { Spacing = 12, MaxWidth = 560 };
        panel.Children.Add(Label(Loc.T(
            "Windows lance chaque désinstalleur. Cette opération peut être définitive. Après sa réussite, Purge envoie uniquement les dossiers cochés à la Corbeille.",
            "Windows runs each uninstaller. This may be permanent. After it succeeds, Purge recycles only checked folders.")));
        var rows = new StackPanel { Spacing = 6 };
        panel.Children.Add(new ScrollViewer { MaxHeight = 300, Content = rows });
        var silent = new CheckBox { IsChecked = false, Content = Loc.T(
            "Utiliser le mode silencieux si disponible", "Use silent mode when available") };
        panel.Children.Add(silent);
        var warning = Label(Loc.T("Le vidage automatique supprimera aussi les anciens éléments de la Corbeille.",
            "Auto-empty will permanently remove older Recycle Bin items too."));
        warning.Foreground = ThemeBrushes.Get("StatusDangerText");
        panel.Children.Add(warning);
        var total = Label("");
        panel.Children.Add(total);
        var dialog = new ContentDialog
        {
            XamlRoot = root, Content = panel, DefaultButton = ContentDialogButton.Close,
            RequestedTheme = ThemeBrushes.IsDarkTheme() ? ElementTheme.Dark : ElementTheme.Light,
            Title = apps.Count == 1 ? Loc.T($"Désinstaller {apps[0].DisplayName} ?", $"Uninstall {apps[0].DisplayName}?")
                : Loc.T("Vérifier les applications", "Review apps"),
            CloseButtonText = Loc.T("Annuler", "Cancel")
        };
        var selected = apps.Where(i => i.CanUninstall).ToHashSet();
        var checks = new List<(InstalledAppItem App, AppLeftoverItem Item, CheckBox Box)>();
        void Update()
        {
            var picked = checks.Where(c => selected.Contains(c.App) && c.Box.IsChecked == true).ToArray();
            var bytes = selected.Sum(i => i.AppBytes) + picked.Sum(c => c.Item.Bytes);
            total.Text = Loc.T($"Estimation · {ByteFormatter.Format(bytes)}", $"Estimated size · {ByteFormatter.Format(bytes)}");
            warning.Visibility = store.AutoEmptyRecycleBin && picked.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            dialog.PrimaryButtonText = Loc.T($"Désinstaller ({selected.Count})", $"Uninstall ({selected.Count})");
            dialog.IsPrimaryButtonEnabled = selected.Count > 0;
        }

        foreach (var app in apps)
        {
            var header = Row(app.DisplayName, app.CanUninstall ? app.InstallLocation ?? app.Publisher : app.UninstallHint,
                app.AppBytes, app.CanUninstall, app.CanUninstall, app.IconSource);
            rows.Children.Add(header);
            foreach (var item in app.Leftovers)
            {
                bool allowed = store.CanReviewLeftover(app, item);
                string title = allowed ? item.ScopeLabel : item.ScopeLabel + Loc.T(" · Conservé", " · Kept");
                var box = Row(title, item.Path, item.Bytes, allowed, false, null);
                box.Margin = new Thickness(18, 0, 0, 0);
                checks.Add((app, item, box));
                rows.Children.Add(box);
                box.Click += (_, _) => Update();
            }
            header.Click += (_, _) =>
            {
                if (header.IsChecked == true) selected.Add(app);
                else selected.Remove(app);
                foreach (var c in checks.Where(c => c.App == app))
                    c.Box.IsEnabled = selected.Contains(app) && store.CanReviewLeftover(app, c.Item);
                Update();
            };
        }
        Update();
        if (await dialog.ShowAsync() != ContentDialogResult.Primary ||
            !ReferenceEquals(context, store.CurrentScanContext) || !selected.All(store.InstalledApps.Contains)) return false;
        var approved = checks.Where(c => selected.Contains(c.App) && c.Box.IsEnabled && c.Box.IsChecked == true)
            .Select(c => c.Item.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return await store.UninstallAppsAndCleanAsync(apps.Where(selected.Contains).ToList(), approved, silent.IsChecked == true) != null;
    }

    private static TextBlock Label(string text) => new()
    {
        Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = ThemeBrushes.Get("TextSecondary")
    };

    private static CheckBox Row(string name, string path, long size, bool enabled, bool selected,
        Microsoft.UI.Xaml.Media.ImageSource? icon)
    {
        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        grid.Children.Add(icon == null ? new FontIcon { Glyph = "\uE8B7", FontSize = 16 }
            : new Image { Source = icon, Width = 20, Height = 20 });
        var lines = new StackPanel { Spacing = 2 };
        lines.Children.Add(new TextBlock { Text = name, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        lines.Children.Add(Label(path));
        Grid.SetColumn(lines, 1);
        grid.Children.Add(lines);
        var bytes = Label(ByteFormatter.Format(size));
        bytes.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(bytes, 2);
        grid.Children.Add(bytes);
        return new CheckBox
        {
            Content = grid, IsChecked = selected, IsEnabled = enabled,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = ThemeBrushes.Get("FillSecondary"), Padding = new Thickness(10, 8, 10, 8), CornerRadius = new(12)
        };
    }
}
