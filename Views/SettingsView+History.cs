using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PurgeWin.Services;
using PurgeWin.Utilities;
using PurgeWin.ViewModels;

namespace PurgeWin.Views;

public sealed partial class SettingsView
{
    private async void OnPreviewScheduleClick(object sender, RoutedEventArgs e)
    {
        if (XamlRoot == null) return;
        using var cancellation = new CancellationTokenSource();
        void Cancel(object s, RoutedEventArgs args) => cancellation.Cancel();
        Unloaded += Cancel;
        BtnPreviewSchedule.IsEnabled = false;
        BtnPreviewSchedule.Content = Loc.T("Analyse…", "Scanning…");
        try
        {
            var settings = AppData.Load<AppSettings>("settings.json");
            var batch = await ScheduledCleanup.ScanAsync(settings, cancellation.Token);
            var rows = await batch.PreviewAsync(cancellation.Token);
            if (XamlRoot != null && !cancellation.IsCancellationRequested &&
                ScheduledCleanup.Plan(settings) == ScheduledCleanup.Plan(PurgeStore.Shared.Settings))
                await ScheduledPreview.ShowAsync(XamlRoot, rows, false);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            App.LogCrash("ScheduledPreview", ex);
            // A different modal may have opened while scanning. Never try to
            // show a second ContentDialog in response to that failure.
            if (IsLoaded) TxtScheduleSub.Text = Loc.T("Aperçu indisponible. Réessayez.", "Preview unavailable. Try again.");
        }
        finally
        {
            Unloaded -= Cancel;
            BtnPreviewSchedule.IsEnabled = true;
            BtnPreviewSchedule.Content = Loc.T("Voir les éléments éligibles", "Preview eligible items");
        }
    }

    private static TextBlock Line(string text, double size = 14) => new()
    {
        Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true
    };

    private async Task ShowHistoryDialogAsync(string title, StackPanel content)
    {
        await new ContentDialog
        {
            Title = title,
            XamlRoot = XamlRoot,
            Content = new ScrollViewer
            {
                MaxHeight = 440,
                HorizontalScrollMode = ScrollMode.Disabled,
                Content = content
            },
            CloseButtonText = Loc.T("Fermer", "Close")
        }.ShowAsync();
    }

    private async void OnHistoryClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not HistoryEntry entry || XamlRoot == null) return;
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(Line(entry.FreedText, 28));
        panel.Children.Add(Line(entry.SummaryText));
        if (entry.Trigger == "transfer" && entry.Destination is { } folder)
            panel.Children.Add(Line(Loc.T("Destination des copies", "Copies saved to") + " · " + folder));
        if (entry.Trigger != "optimization" && !entry.RecycleBinEmptied && entry.ItemCount > 0)
            panel.Children.Add(Line(Loc.T("Le volume indiqué inclut les éléments de la Corbeille.",
                "The reported volume includes items in the Recycle Bin."), 12));

        void Section(string heading, List<string> rows, int total)
        {
            if (rows.Count == 0 && total == 0) return;
            var label = Line($"{heading} · {Math.Max(total, rows.Count)}", 17);
            label.Margin = new Thickness(0, 10, 0, 0);
            panel.Children.Add(label);
            foreach (var row in rows) panel.Children.Add(Line(row, 13));
            if (total > rows.Count)
                panel.Children.Add(Line(Loc.T($"Détails conservés pour {rows.Count} éléments sur {total}.",
                    $"Details retained for {rows.Count} of {total} items."), 12));
        }
        Section(entry.Trigger == "optimization" ? Loc.T("Tâches effectuées", "Completed tasks")
            : entry.Trigger == "uninstall" ? Loc.T("Applications désinstallées et dossiers traités", "Uninstalled apps and processed folders")
            : entry.Trigger == "transfer" ? Loc.T("Copies vérifiées, originaux à la Corbeille", "Verified copies, originals recycled")
            : entry.RecycleBinEmptied ? Loc.T("Supprimés définitivement", "Permanently deleted")
            : Loc.T("Envoyés à la Corbeille", "Moved to Recycle Bin"), entry.Moved ?? [], entry.ItemCount);
        Section(Loc.T("Ignorés ou en échec", "Skipped or failed"), entry.Skipped ?? [], entry.SkippedCount);
        await ShowHistoryDialogAsync(entry.DateText, panel);
    }

    private async void OnYearRecapClick(object sender, RoutedEventArgs e)
    {
        if (XamlRoot != null) await YearRecap.ShowAsync(XamlRoot, PurgeStore.Shared.History);
    }
}
