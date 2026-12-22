using Avalonia.Controls;
using PurgeWin.Services;

namespace Purge.Linux;

sealed record TrashEntry(string Original, DateTime Deleted, string Stored, string Info);

/// Home trash per the FreeDesktop spec: Trash/files/X + Trash/info/X.trashinfo.
/// Works on every GLib (gio trash --restore needs 2.82+).
static class TrashRestore
{
    public static List<TrashEntry> List(string data, int max = 300)
    {
        var root = Path.Combine(data, "Trash");
        var list = new List<TrashEntry>();
        if (!ScanFiles.CanWalkRoot(Path.Combine(root, "info"))) return list;
        try
        {
            foreach (var info in Directory.EnumerateFiles(Path.Combine(root, "info"), "*.trashinfo"))
            {
                try
                {
                    var lines = File.ReadLines(info).Take(8).ToArray();
                    var raw = lines.FirstOrDefault(l => l.StartsWith("Path=", StringComparison.Ordinal))?[5..];
                    var stored = Path.Combine(root, "files", Path.GetFileNameWithoutExtension(info));
                    if (raw == null || Uri.UnescapeDataString(raw) is not { } original
                        || !Path.IsPathFullyQualified(original) || !Path.Exists(stored)) continue;
                    var date = lines.FirstOrDefault(l => l.StartsWith("DeletionDate=", StringComparison.Ordinal))?[13..];
                    list.Add(new(original, DateTime.TryParse(date, out var when) ? when : DateTime.MinValue, stored, info));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return list.OrderByDescending(x => x.Deleted).Take(max).ToList();
    }

    // Only back into an existing, link-free folder of the home, never over a file.
    public static bool Restore(string home, TrashEntry entry)
    {
        var parent = Path.GetDirectoryName(entry.Original);
        if (parent == null || !Trash.IsUnder(entry.Original, home) || Path.Exists(entry.Original)
            || !Directory.Exists(parent) || PathExpander.IsReparsePoint(parent) || PathExpander.HasReparsePointAncestor(parent)
            || PathExpander.IsReparsePoint(entry.Stored)) return false;
        try
        {
            if (Directory.Exists(entry.Stored)) Directory.Move(entry.Stored, entry.Original);
            else File.Move(entry.Stored, entry.Original, overwrite: false);
            File.Delete(entry.Info);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}

sealed partial class Shell
{
    async Task RestoreAsync()
    {
        if (Program.Capture != null || !OperatingSystem.IsLinux() || busy) return;
        var entries = await Task.Run(() => TrashRestore.List(new DesktopPaths(home, true).Data));
        var picked = new HashSet<TrashEntry>();
        var dialog = Popup(T("Restaurer", "Restore"), 680, 480);
        var restore = Btn(T("Restaurer", "Restore"), () => dialog.Close(true), true);
        restore.IsEnabled = false;
        var box = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 14, Margin = new(22) };
        box.Children.Add(Note(entries.Count == 0 ? T("La corbeille est vide.", "Trash is empty.")
            : T("Les plus récents d’abord. Chaque élément retourne à son emplacement d’origine.", "Most recent first. Each item returns to its original location.")));
        var list = Stack(4);
        foreach (var entry in entries)
        {
            var check = new CheckBox { Content = Note((entry.Deleted == default ? T("Date inconnue", "Unknown date") : $"{entry.Deleted:g}") + "   ·   " + entry.Original) };
            Named(check, entry.Original, false);
            check.IsCheckedChanged += (_, _) => { if (check.IsChecked == true) picked.Add(entry); else picked.Remove(entry); restore.IsEnabled = picked.Count > 0; };
            list.Children.Add(check);
        }
        var scroll = Scroll(list); Grid.SetRow(scroll, 1); box.Children.Add(scroll);
        var right = Stack(8, true);
        right.Children.Add(Dismiss(dialog, entries.Count == 0 ? T("Fermer", "Close") : T("Annuler", "Cancel")));
        if (entries.Count > 0) right.Children.Add(restore);
        var buttons = Row(Btn(T("Ouvrir la corbeille", "Open Trash") + "  ↗", () => Open("trash:///")), right);
        Grid.SetRow(buttons, 2); box.Children.Add(buttons); dialog.Content = box;
        if (!await dialog.ShowDialog<bool>(this) || picked.Count == 0) return;
        int restored = await Task.Run(() => picked.Count(e => TrashRestore.Restore(home, e)));
        status = $"{restored}/{picked.Count} " + T($"restauré{S(restored)}", "restored")
            + (restored < picked.Count ? T(" · dossier d’origine absent ou nom déjà pris", " · original folder missing or name taken") : "");
        var trash = await Task.Run(() => DesktopMeta.MeasureTrash(new DesktopPaths(home, true).Data));
        if (scan != null) scan = scan with { TrashBytes = trash.Bytes, TrashCount = trash.Count };
        Paint();
    }
}
