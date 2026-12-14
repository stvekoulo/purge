using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PurgeWin.Models;
using PurgeWin.Services;
using PurgeWin.Utilities;
using Windows.UI;

namespace PurgeWin.Views;

internal static partial class YearRecap
{
    private sealed record CacheTotal(string Title, int Count, long Bytes);

    private static CacheTotal[] CacheTotals(HistoryEntry[] entries)
    {
        // Match against bundled labels only. Manual cleans may contain personal
        // files and are never candidates for a named export.
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in CacheCatalog.Entries.Where(e => e.CleanMode == CleanMode.Folder))
        foreach (var template in entry.Paths)
        {
            var expanded = Environment.ExpandEnvironmentVariables(template);
            if (expanded.Contains('*') || expanded.Contains('%')) continue;
            if (PathScope.Normalize(expanded) is { } path) names[path] = entry.DisplayName;
        }
        return Singles(entries).Where(e => e.Trigger is "safe" or "scheduled")
            .Select(e => (Name: names.GetValueOrDefault(e.Moved[0]), Bytes: e.FreedBytes))
            .Where(row => !string.IsNullOrWhiteSpace(row.Name)).GroupBy(row => row.Name!)
            .Select(g => new CacheTotal(g.Key, g.Count(), g.Sum(i => i.Bytes)))
            .OrderByDescending(g => g.Bytes).ThenBy(g => g.Title).ToArray();
    }

    private static void AddShareCard(StackPanel panel, IGrouping<int, CleanupSummary> group, HistoryEntry[] entries)
    {
        var totals = CacheTotals(entries);
        var named = new CheckBox
        {
            Content = Loc.T("Inclure les principaux caches identifiés", "Include top identified caches"),
            Visibility = totals.Length >= 3 ? Visibility.Visible : Visibility.Collapsed
        };
        var preview = new Viewbox { Stretch = Stretch.Uniform, MaxWidth = 360 };
        var save = new Button { Content = Loc.T("Enregistrer le PNG", "Save PNG") };
        var copy = new Button { Content = Loc.T("Copier", "Copy") };
        var note = Label("", 12);
        var bands = group.GroupBy(s => s.Date.Month).OrderBy(m => m.Key)
            .Select(m => m.Sum(i => i.Bytes)).Where(b => b > 0).ToArray();
        void UpdateCard()
        {
            var include = named.IsChecked == true;
            preview.Child = CreateCard(group.Key, bands, include ? totals.Take(5).ToArray() : []);
            note.Text = include
                ? Loc.T("L’image inclut les noms de caches affichés. Aucun chemin ni fichier personnel.",
                    "Includes the cache labels shown. No paths or personal files.")
                : Loc.T("L’image contient uniquement l’année, le volume et le motif.",
                    "Only the year, volume and pattern appear in the image.");
        }
        async Task ExportAsync(bool toClipboard)
        {
            if (preview.Child is not FrameworkElement card) return;
            save.IsEnabled = copy.IsEnabled = named.IsEnabled = false;
            try
            {
                if (!await ExportCardAsync(card, group.Key, toClipboard)) return;
                note.Text = toClipboard ? Loc.T("Image copiée.", "Image copied.") : Loc.T("Image enregistrée.", "Image saved.");
            }
            catch (Exception)
            {
                note.Text = Loc.T("Export impossible. Réessayez.", "Could not export the image. Try again.");
            }
            finally { save.IsEnabled = copy.IsEnabled = named.IsEnabled = true; }
        }
        named.Click += (_, _) => UpdateCard();
        save.Click += async (_, _) => await ExportAsync(false);
        copy.Click += async (_, _) => await ExportAsync(true);
        UpdateCard();
        panel.Children.Add(preview);
        panel.Children.Add(named);
        panel.Children.Add(note);
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { save, copy } });
        var repeat = totals.FirstOrDefault(t => t.Count >= 5 && t.Bytes >= 500_000_000);
        if (repeat != null)
            panel.Children.Add(Label(Loc.T("Cache récurrent", "Recurring cache")
                + $" · {repeat.Title} · {repeat.Count} × · {ByteFormatter.Format(repeat.Bytes)}"));
    }

    private static SolidColorBrush Ink(uint rgb) => new(Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));

    private static FrameworkElement CreateCard(int year, long[] bands, CacheTotal[] items)
    {
        var card = new StackPanel { Width = 360, Background = Ink(0xF6F3EB), Padding = new Thickness(18), Spacing = 8 };
        TextBlock Text(string value, int size) => new()
        {
            Text = value, FontSize = size, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = Ink(0x20211F), IsTextScaleFactorEnabled = false, TextTrimming = TextTrimming.CharacterEllipsis
        };
        card.Children.Add(Text($"PURGE     /     {year}.zip", 14));
        card.Children.Add(Text(ByteFormatter.Format(bands.Sum()), 42));
        card.Children.Add(Pattern(year, bands));
        foreach (var item in items)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var size = Text(ByteFormatter.Format(item.Bytes), 13);
            Grid.SetColumn(size, 1);
            row.Children.Add(Text(item.Title, 13));
            row.Children.Add(size);
            card.Children.Add(row);
        }
        return card;
    }

    // Width tracks monthly volume. Shift the lower bands with a stable
    // year-specific seed so the same recap always produces the same artwork.
    private static Canvas Pattern(int year, long[] weights)
    {
        uint[] colors = [0xFA5C35, 0x355BDD, 0xFEBF43, 0x488974, 0x9B8CE8, 0x212421];
        double total = weights.Sum();
        var canvas = new Canvas { Width = 324, Height = 112 };
        uint seed = unchecked((uint)(year + weights.Sum()));
        for (int row = 0; row < 7; row++)
        {
            seed = unchecked(seed * 1664525 + 1013904223);
            var offset = row == 0 ? 0 : (int)(seed % 61) - 30;
            double x = offset;
            for (int i = 0; i < weights.Length; i++)
            {
                double end = x + 324d * weights[i] / total;
                for (int wrap = -324; wrap <= 324; wrap += 324)
                {
                    double left = Math.Max(0, Math.Round(x) + wrap);
                    double right = Math.Min(324, Math.Round(end) + wrap);
                    if (right <= left) continue;
                    var stripe = new Border
                    {
                        Background = Ink(colors[i % colors.Length]), Width = right - left, Height = row == 0 ? 52 : 10
                    };
                    Canvas.SetLeft(stripe, left);
                    Canvas.SetTop(stripe, row == 0 ? 0 : 52 + (row - 1) * 10);
                    canvas.Children.Add(stripe);
                }
                x = end;
            }
        }
        return canvas;
    }
}
