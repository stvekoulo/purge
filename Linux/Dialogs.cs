using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using PurgeWin.Services;

namespace Purge.Linux;

sealed partial class Shell
{
    // Owned windows inherit nothing from this one: font, colors and icon are set here.
    Window Popup(string title, double width, double height = 0)
    {
        var dialog = new Window
        {
            Title = title, Background = Bg, Width = width, FontFamily = FontFamily, Icon = Icon,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, RequestedThemeVariant = RequestedThemeVariant
        };
        if (height > 0) dialog.Height = height; else dialog.SizeToContent = SizeToContent.Height;
        return dialog;
    }

    /// Closes the dialog with "false". Escape does the same.
    Button Dismiss(Window dialog, string label, bool primary = false)
    {
        var button = Btn(label, () => dialog.Close(false), primary);
        button.IsCancel = true;
        return button;
    }

    async Task<bool> Ask(string title, string detail, string confirm, string? cancel = null)
    {
        var dialog = Popup(title, 490);
        var content = Stack(18); content.Margin = new(24);
        var heading = Text(title, 18, Ink, true); heading.TextWrapping = TextWrapping.Wrap;
        content.Children.Add(heading);
        content.Children.Add(Note(detail));
        content.Children.Add(Row(Dismiss(dialog, cancel ?? T("Annuler", "Cancel")), Btn(confirm, () => dialog.Close(true), true)));
        dialog.Content = content;
        return await dialog.ShowDialog<bool>(this);
    }

    /// Lists every path before anything goes to Trash.
    async Task<bool> ReviewAsync(Item[] batch, string[] skipped)
    {
        var dialog = Popup(T("Confirmer", "Confirm"), 640, 440);
        var box = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 18, Margin = new(22) };
        string size = SizeOf(batch.Sum(x => x.Size)), s = S(batch.Length);
        box.Children.Add(Note(T($"Déplacer {batch.Length} élément{s} ({size}) dans la corbeille ? Vérifiez tous les chemins, y compris ceux que le filtre masque.",
            $"Move {batch.Length} item{s} ({size}) to Trash? Review every path, including those hidden by the filter.")
            + (skipped.Length == 0 ? "" : T("\nLaissés en place, application ouverte : ", "\nLeft in place, app is open: ") + string.Join(", ", skipped))));
        var preview = new ListBox
        {
            ItemsSource = batch.Select(x => x.Path).ToList(),
            ItemTemplate = new FuncDataTemplate<string>((path, _) => Note(path))
        };
        Grid.SetRow(preview, 1); box.Children.Add(preview);
        var buttons = Row(Dismiss(dialog, T("Annuler", "Cancel")),
            Btn(T("Déplacer dans la corbeille", "Move to Trash"), () => dialog.Close(true), true));
        Grid.SetRow(buttons, 2); box.Children.Add(buttons); dialog.Content = box;
        return await dialog.ShowDialog<bool>(this);
    }

    async Task PreviewItemAsync(Item item)
    {
        if (Program.Capture != null) return;
        var dialog = Popup(T("Aperçu", "Preview"), 540);
        var panel = Stack(12); panel.Margin = new(22);
        Bitmap? picture = null;
        if (item.Kind == LargeKind.Image && !item.IsDir && item.Size <= 25L << 20 && File.Exists(item.Path)
            && !PathExpander.IsReparsePoint(item.Path) && !PathExpander.HasReparsePointAncestor(item.Path))
        {
            try
            {
                picture = await Task.Run(() => { using var stream = File.OpenRead(item.Path); return Bitmap.DecodeToWidth(stream, 480); });
                panel.Children.Add(new Image { Source = picture, MaxHeight = 260, Stretch = Stretch.Uniform });
            }
            catch { } // not a readable picture: the details below are enough
        }
        var title = Text(item.Title, 16, Ink, true); title.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(title);
        panel.Children.Add(Text($"{SizeOf(item.Size)}  ·  {item.Modified.ToLocalTime():g}", 13, Muted));
        if (!string.IsNullOrWhiteSpace(item.Detail)) panel.Children.Add(Note(item.Detail));
        if (item.Ollama is { Exclusive.Length: var n })
            panel.Children.Add(Note(T($"Manifeste et {n} couche{S(n)} utilisée{S(n)} par ce seul modèle. Les couches partagées restent intactes.",
                $"Manifest and {n} layer{S(n)} used by this model only. Shared layers stay intact.")));
        panel.Children.Add(Note(item.Path));
        var actions = Stack(8, true);
        Button? copy = null;
        copy = Btn(T("Copier le chemin", "Copy path"), async () =>
        {
            if (Clipboard == null) return;
            try { await Clipboard.SetTextAsync(item.Path); copy!.Content = Text(T("Copié  ✓", "Copied  ✓"), 12, Ink, true); }
            catch (Exception e) { copy!.Content = Text(e.Message, 12, Ink, true); }
        });
        actions.Children.Add(copy);
        actions.Children.Add(Btn(T("Ouvrir le dossier", "Open folder"), () => Open(item.IsDir ? item.Path : Path.GetDirectoryName(item.Path)!)));
        panel.Children.Add(Row(actions, Dismiss(dialog, T("Fermer", "Close"), true)));
        dialog.Content = panel;
        await dialog.ShowDialog(this);
        picture?.Dispose();
    }
}
