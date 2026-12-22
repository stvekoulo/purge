using Avalonia.Controls;
using Avalonia.Layout;

namespace Purge.Linux;

sealed partial class Shell
{
    Control BuildListRow(Item item, Dictionary<Item, List<Item>> groups, Action onSelectionChanged)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), ColumnSpacing = 10, Margin = new(12, 10) };
        var members = groups.GetValueOrDefault(item) ?? [item];
        if (item.Eligible)
        {
            var box = Named(new CheckBox { IsChecked = members.All(selected.Contains) ? true : members.Any(selected.Contains) ? null : false,
                VerticalAlignment = VerticalAlignment.Center }, item.Title);
            box.IsCheckedChanged += (_, _) => { if (box.IsChecked == true) selected.UnionWith(members); else selected.ExceptWith(members); onSelectionChanged(); };
            row.Children.Add(box);
        }
        else if (page == Page.Apps) row.Children.Add(AppIconBox(item, 30));

        var texts = Stack(2); Grid.SetColumn(texts, 1);
        texts.Children.Add(Text(item.Title, 13, Ink, true));
        var pathText = Text(DetailOf(item, groups.ContainsKey(item) ? members.Count : 0), 12, Muted);
        ToolTip.SetTip(pathText, item.Path); texts.Children.Add(pathText);
        if (item.Keeper != null)
        {
            var kept = Text(T("Conservé · ", "Keep · ") + item.Keeper, 12, Accent);
            ToolTip.SetTip(kept, item.Keeper); texts.Children.Add(kept);
        }
        row.Children.Add(texts);

        var size = Text(item.Size > 0 ? SizeOf(item.Size) : "", 12, Ink, true); Grid.SetColumn(size, 2); row.Children.Add(size);
        var btns = Stack(6, true); Grid.SetColumn(btns, 3);
        if (page == Page.Duplicates && item.GroupId != null)
        {
            var keep = Btn(T("Garder", "Keep"), () => { if (scan?.SwapKeeper(item) == true) { selected.IntersectWith(scan.Rows); Paint(); } });
            ToolTip.SetTip(keep, T("Garder cette copie à la place de l’autre", "Keep this copy instead of the other one"));
            btns.Children.Add(keep);
        }
        if (page == Page.Large)
            btns.Children.Add(Btn(T("Aperçu", "Preview"), () => _ = PreviewItemAsync(item)));
        btns.Children.Add(page switch
        {
            Page.Cache when groups.ContainsKey(item) => Named(Btn("›", () => { cacheDetail = item.Title; offset = 0; Paint(); }), T("Examiner les fichiers", "Review files")),
            Page.Startup => Btn(item.Disabled ? T("Activer", "Enable") : T("Désactiver", "Disable"), () => _ = SwitchStartup(item)),
            Page.Apps => Btn(T("Gérer", "Manage") + " ↗", () => _ = Manage(item)),
            _ => Named(Btn("↗", () => Open(item.IsDir ? item.Path : Path.GetDirectoryName(item.Path)!)), T("Ouvrir le dossier", "Open folder"))
        });
        row.Children.Add(btns);
        return row;
    }

    /// Second line of a row. count is 0 for a single file.
    string DetailOf(Item item, int count)
    {
        if (count > 0)
            return T($"{count} fichier{S(count)} · ", $"{count} file{S(count)} · ")
                + (!string.IsNullOrEmpty(item.Detail) ? item.Detail : item.Eligible ? T("À vérifier", "Review") : T("Lecture seule", "Read only"));
        if (page == Page.Startup) return (item.Disabled ? T("Désactivée · ", "Disabled · ") : T("Activée · ", "Enabled · ")) + item.Path;
        return !string.IsNullOrEmpty(item.Detail) && page is Page.Dev or Page.Large ? $"{item.Detail} · {item.Path}" : item.Path;
    }
}
