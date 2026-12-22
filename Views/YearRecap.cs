using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PurgeWin.Services;
using PurgeWin.Utilities;

namespace PurgeWin.Views;

internal static partial class YearRecap
{
    private static IEnumerable<IGrouping<int, CleanupSummary>> Years(HistoryLog history) =>
        history.Summaries.Where(s => s.Count > 0 || s.Bytes > 0)
            .GroupBy(s => s.Date.Year).OrderByDescending(g => g.Key);

    private static bool Eligible(IGrouping<int, CleanupSummary> group) =>
        group.Count() >= 10 && group.Sum(i => i.Bytes) >= 5L << 30;

    public static int? PromotedYear(HistoryLog history, DateTime date)
    {
        if (date.Month is not (1 or 12)) return null;
        var year = date.Month == 1 ? date.Year - 1 : date.Year;
        return Years(history).Any(g => g.Key == year && Eligible(g)) ? year : null;
    }

    private static TextBlock Label(string text, double size = 14) => new()
    {
        Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap
    };

    public static async Task ShowAsync(XamlRoot root, HistoryLog history, int? year = null)
    {
        var years = Years(history).ToArray();
        if (years.Length == 0) return;
        var picker = new ComboBox
        {
            ItemsSource = years.Select(g => g.Key.ToString()).ToArray()
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(picker, Loc.T("Année", "Year"));
        var details = new StackPanel { Spacing = 10 };
        var scroll = new ScrollViewer { Content = details, MaxHeight = 440, HorizontalScrollMode = ScrollMode.Disabled };
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = Loc.T("Bilan annuel", "Annual recap"),
            Content = new StackPanel { Spacing = 12, Children = { picker, scroll } },
            CloseButtonText = Loc.T("Fermer", "Close")
        };
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedIndex < 0) return;
            details.Children.Clear();
            var group = years[picker.SelectedIndex];
            var entries = history.Entries.Where(e => e.Date.Year == group.Key).ToArray();
            if (Eligible(group))
            {
                AddShareCard(details, group, entries);
                AddHighlights(details, group, entries);
            }
            else
            {
                details.Children.Add(Label(ByteFormatter.Format(group.Sum(i => i.Bytes)), 30));
                details.Children.Add(Label(Loc.T("La carte annuelle est disponible à partir de 10 nettoyages et 5 Go.",
                    "The annual card is available after 10 cleanups and 5 GB."), 12));
            }
            AddBreakdown(details, group);
            scroll.ChangeView(null, 0, null, true);
        };
        picker.SelectedIndex = Math.Max(0, Array.FindIndex(years, g => g.Key == year));
        await dialog.OpenAsync();
    }

    private static void AddBreakdown(StackPanel panel, IGrouping<int, CleanupSummary> group)
    {
        var scheduled = group.Count(i => i.Trigger == "scheduled");
        var biggest = group.MaxBy(i => i.Bytes)!;
        panel.Children.Add(Label(Loc.T($"{group.Count()} nettoyage{Loc.S(group.Count())}, dont {scheduled} planifié{Loc.S(scheduled)}",
            $"{group.Count()} cleanup{Loc.S(group.Count())}, including {scheduled} scheduled"), 17));
        panel.Children.Add(Label(Loc.T("Plus gros nettoyage", "Largest cleanup")
            + $" · {biggest.Date.ToString("d MMMM", Loc.Culture)} · {ByteFormatter.Format(biggest.Bytes)}"));
        var months = group.GroupBy(i => i.Date.Month).OrderBy(m => m.Key)
            .Select(m => (Name: Loc.Culture.DateTimeFormat.GetMonthName(m.Key), Bytes: m.Sum(i => i.Bytes))).ToArray();
        var max = Math.Max(1, months.Max(m => m.Bytes));
        foreach (var month in months)
        {
            panel.Children.Add(Label($"{month.Name} · {ByteFormatter.Format(month.Bytes)}", 13));
            var bar = new ProgressBar { Value = 100d * month.Bytes / max };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(bar, month.Name);
            panel.Children.Add(bar);
        }
        panel.Children.Add(Label(Loc.T("Volume enregistré, Corbeille comprise. Les anciens détails supprimés sont exclus.",
            "Recorded volume includes the Recycle Bin. Previously discarded details are excluded."), 12));
    }

    // Multi-item entries only store their combined size. Attribute bytes to a
    // single item only where the original record actually supports that claim.
    private static IEnumerable<HistoryEntry> Singles(HistoryEntry[] entries) =>
        entries.Where(e => e.ItemCount == 1 && e.Moved is { Count: 1 } && e.FreedBytes > 0
            && e.Trigger is "scheduled" or "safe" or "manual");

    private static void AddHighlights(StackPanel panel, IGrouping<int, CleanupSummary> group, HistoryEntry[] entries)
    {
        var biggest = Singles(entries).MaxBy(e => e.FreedBytes);
        if (biggest is { FreedBytes: >= 3_000_000_000 })
            panel.Children.Add(Label(Loc.T("Plus gros élément mesuré séparément", "Largest separately measured item")
                + $" · {ByteFormatter.Format(biggest.FreedBytes)}"));
        var apps = entries.Where(e => e.Trigger == "uninstall")
            .SelectMany(e => e.Moved ?? []).Where(name => !string.IsNullOrWhiteSpace(name) && !Path.IsPathRooted(name))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (apps.Length >= 3)
            panel.Children.Add(Label(Loc.T("Applications désinstallées", "Uninstalled apps") + " · " + string.Join(", ", apps)));
        if (group.Count() < 20) return;
        var day = group.GroupBy(e => e.Date.DayOfWeek).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First();
        if (day.Count() * 4 < group.Count()) return;
        var hour = day.GroupBy(e => e.Date.Hour).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
        var dayName = Loc.Culture.DateTimeFormat.GetDayName(day.Key);
        panel.Children.Add(Label(Loc.T($"Jour favori · {dayName} vers {hour} h ({day.Count()} nettoyages)",
            $"Busiest day · {dayName} around {hour:00}:00 ({day.Count()} cleanups)")));
    }
}
