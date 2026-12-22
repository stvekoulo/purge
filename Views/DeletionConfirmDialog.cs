using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PurgeWin.Models;
using PurgeWin.Services;
using PurgeWin.Theme;
using PurgeWin.Utilities;

namespace PurgeWin.Views;

/// Purge for Windows: confirms moving selected items to the
/// Windows Recycle Bin, highlighting any "Check first" (Medium) items at the top.
public static class DeletionConfirmDialog
{
    public sealed record Candidate(string Title, string Subtitle, long Bytes, SafetyLevel Level, string? CacheKey = null, bool Synced = false);

    public static Candidate Cache(CacheItem item) =>
        new(item.Title, string.Join(Environment.NewLine, item.Paths), item.Bytes, item.Level, item.Entry.Key);

    public static Candidate Dev(DevItem item) =>
        new(item.Title, string.Join(Environment.NewLine, item.Paths), item.Bytes, item.Level, item.Id);

    public static Task<bool> ConfirmSafeAsync(XamlRoot? root)
    {
        var store = PurgeWin.ViewModels.PurgeStore.Shared;
        return ConfirmAsync(root, () => store.CacheItems.Where(i => i.IsSafe).Select(Cache)
            .Concat(store.DevItems.Where(i => i.IsSafe && i.Section == DevSectionKind.GlobalCache).Select(Dev)));
    }

    public static async Task<bool> ConfirmAsync(XamlRoot? xamlRoot, Func<IEnumerable<Candidate>> readSelection)
    {
        var store = PurgeWin.ViewModels.PurgeStore.Shared;
        if (xamlRoot is null || store.IsScanning || store.IsCleaning || !store.HasActiveDrives) return false;
        var context = store.CurrentScanContext;
        var roots = store.ActiveDriveRoots;
        var candidates = readSelection().ToList();
        if (candidates.Count == 0) return false;
        bool IsCurrent() => ReferenceEquals(context, store.CurrentScanContext)
            && !store.IsScanning && !store.IsCleaning
            && roots.SequenceEqual(store.ActiveDriveRoots, StringComparer.OrdinalIgnoreCase)
            && candidates.SequenceEqual(readSelection());

        long totalBytes = candidates.Sum(c => c.Bytes);
        int checkCount = candidates.Count(c => c.Level != SafetyLevel.Safe);
        var runningApps = RunningAppDetector.FindRunning(candidates.Select(c => c.CacheKey).OfType<string>());

        var rootPanel = new StackPanel { Spacing = 10, MaxWidth = 480 };
        var summary = new TextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap };
        rootPanel.Children.Add(summary);
        if (candidates.Any(c => c.Synced))
            rootPanel.Children.Add(new TextBlock
            {
                Text = Loc.T("La suppression se synchronise avec OneDrive et vos autres appareils. Pour conserver les fichiers en ligne, annulez puis choisissez de libérer l’espace local.",
                    "Deletion syncs to OneDrive and your other devices. To keep files online, cancel and choose to free local space."),
                TextWrapping = TextWrapping.Wrap,
                Foreground = ThemeBrushes.Get("StatusDangerText"),
            });

        CheckBox? closeRunningCheck = null;
        if (runningApps.Count > 0)
        {
            var names = string.Join(", ", runningApps.Select(r => r.AppName));
            var appStack = new StackPanel { Spacing = 6 };
            appStack.Children.Add(new TextBlock
            {
                Text = Loc.T(
                    $"Applications en cours d'exécution : {names}",
                    $"Running applications detected: {names}"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Foreground = ThemeBrushes.Get("StatusCheckText"),
            });
            closeRunningCheck = new CheckBox
            {
                IsChecked = false,
                FontSize = 12,
                Content = Loc.T(
                    "Demander la fermeture de ces applications",
                    "Ask these applications to close before cleaning"),
            };
            appStack.Children.Add(closeRunningCheck);
            rootPanel.Children.Add(new Border
            {
                Background = ThemeBrushes.Get("StatusCheckFill"),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 8, 12, 8),
                Child = appStack,
            });
        }

        if (checkCount > 0)
        {
            var warnBorder = new Border
            {
                Background = ThemeBrushes.Get("StatusCheckFill"),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 8, 12, 8),
            };
            warnBorder.Child = new TextBlock
            {
                Text = Loc.T(
                    $"⚠ {checkCount} élément{(checkCount > 1 ? "s" : "")} marqué{(checkCount > 1 ? "s" : "")} « À vérifier » : assurez-vous de ne plus en avoir besoin.",
                    $"⚠ {checkCount} item{(checkCount > 1 ? "s" : "")} marked 'Check first': make sure you won't miss {(checkCount > 1 ? "them" : "it")}."),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Foreground = ThemeBrushes.Get("StatusCheckText"),
            };
            rootPanel.Children.Add(warnBorder);
        }

        var ordered = candidates.OrderByDescending(c => c.Level.SortOrder()).ThenByDescending(c => c.Bytes).ToArray();
        var list = new StackPanel { Spacing = 6 };
        var scroll = new ScrollViewer { Content = list, MaxHeight = 240, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        rootPanel.Children.Add(scroll);

        const int pageSize = 25;
        int start = 0;
        var previous = new Button { Content = Loc.T("Précédent", "Previous") };
        var next = new Button { Content = Loc.T("Suivant", "Next") };
        var range = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        void ShowPage(int offset)
        {
            start = offset;
            int end = Math.Min(ordered.Length, start + pageSize);
            list.Children.Clear();
            for (int i = start; i < end; i++) list.Children.Add(CreateRow(ordered[i]));
            range.Text = $"{start + 1}–{end} / {ordered.Length}";
            previous.IsEnabled = start > 0;
            next.IsEnabled = end < ordered.Length;
            if (scroll.IsLoaded) scroll.ChangeView(null, 0, null, true);
        }
        if (ordered.Length > pageSize)
        {
            previous.Click += (_, _) => ShowPage(start - pageSize);
            next.Click += (_, _) => ShowPage(start + pageSize);
            rootPanel.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 12,
                HorizontalAlignment = HorizontalAlignment.Center,
                Children = { previous, range, next }
            });
        }
        ShowPage(0);

        var dlg = new ContentDialog
        {
            XamlRoot = xamlRoot,
            Title = Loc.T("Vérifier la sélection", "Review selection"),
            Content = rootPanel,
            CloseButtonText = Loc.T("Annuler", "Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };

        var empty = new CheckBox { IsChecked = store.AutoEmptyRecycleBin,
            Content = Loc.T("Vider la Corbeille après chaque nettoyage", "Empty Recycle Bin after every cleanup") };
        rootPanel.Children.Add(empty);
        var emptyWarning = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap,
            Text = Loc.T("Ce réglage est enregistré à la confirmation. Il supprime aussi les anciens éléments après les nettoyages manuels uniquement.",
                "Confirmation saves this setting. It also permanently deletes older Recycle Bin items after manual cleanups only."),
            Foreground = ThemeBrushes.Get("StatusDangerText") };
        rootPanel.Children.Add(emptyWarning);
        void UpdateAction()
        {
            bool permanent = empty.IsChecked == true;
            emptyWarning.Visibility = permanent ? Visibility.Visible : Visibility.Collapsed;
            dlg.PrimaryButtonText = permanent ? Loc.T("Nettoyer et vider", "Clean and empty")
                : Loc.T("Vers la Corbeille", "Move to Recycle Bin");
            var unit = candidates.Count == 1 ? Loc.T("élément", "item") : Loc.T("éléments", "items");
            summary.Text = $"{store.ScopeTitle} · {candidates.Count} {unit} · {ByteFormatter.Format(totalBytes)}\n"
                + (permanent
                    ? Loc.T("Toute la Corbeille des disques concernés sera vidée définitivement.", "The entire Recycle Bin on the affected drives will be permanently emptied.")
                    : Loc.T("L’espace reste occupé jusqu’au vidage de la Corbeille.", "Space remains in use until the Recycle Bin is emptied."));
        }
        empty.Checked += (_, _) => UpdateAction();
        empty.Unchecked += (_, _) => UpdateAction();
        UpdateAction();
        if (await dlg.OpenAsync() != ContentDialogResult.Primary || !IsCurrent()) return false;
        if (closeRunningCheck?.IsChecked == true && runningApps.Count > 0)
        {
            await RunningAppDetector.CloseGracefullyAsync(runningApps);
            if (!IsCurrent()) return false;
        }
        if (store.AutoEmptyRecycleBin != (empty.IsChecked == true))
            store.SetAutoEmptyRecycleBin(empty.IsChecked == true);
        return true;
    }

    private static Border CreateRow(Candidate item)
    {
        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Spacing = 2 };
        left.Children.Add(new TextBlock
        {
            Text = $"{item.Title} · {item.Level.DisplayName()}",
            FontSize = 13,
            FontWeight = FontWeights.Medium,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            Foreground = ThemeBrushes.Get("TextPrimary"),
        });
        left.Children.Add(new TextBlock
        {
            Text = item.Subtitle,
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            Foreground = ThemeBrushes.Get("TextTertiary"),
        });

        var right = new TextBlock
        {
            Text = ByteFormatter.Format(item.Bytes),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = ThemeBrushes.Get("TextSecondary"),
        };
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);

        return new Border
        {
            Background = ThemeBrushes.Get("FillSecondary"),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 8, 12, 8),
            Child = grid,
        };
    }
}
