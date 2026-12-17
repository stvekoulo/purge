using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using PurgeWin.Services;

namespace Purge.Linux;

static class LinuxMover
{
    public static string CopyUnique(string sourcePath, string destFolder)
    {
        var source = new FileInfo(sourcePath);
        if (!source.Exists || PathExpander.IsReparsePoint(sourcePath) || PathExpander.HasReparsePointAncestor(sourcePath))
            throw new IOException(sourcePath);
        using var locked = source.Open(FileMode.Open, FileAccess.Read, FileShare.Read);
        for (int n = 1; n <= 1000; n++)
        {
            string name = n == 1 ? source.Name : $"{Path.GetFileNameWithoutExtension(source.Name)} ({n}){source.Extension}";
            var target = Path.Combine(destFolder, name);
            try { File.Copy(sourcePath, target, overwrite: false); }
            catch (IOException) when (File.Exists(target)) { continue; }
            using (var output = File.Open(target, FileMode.Open, FileAccess.Write, FileShare.None))
                output.Flush(flushToDisk: true);
            return target;
        }
        throw new IOException(destFolder);
    }
}

sealed partial class Shell
{
    Control BuildListRow(Item item, Dictionary<Item, List<Item>> groups, Action onSelectionChanged)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), ColumnSpacing = 10, Margin = new(12, 10) };
        var members = groups.GetValueOrDefault(item) ?? [item];
        if (item.Eligible)
        {
            var box = new CheckBox { IsChecked = members.All(selected.Contains) ? true : members.Any(selected.Contains) ? null : false, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(box, item.Path);
            box.IsCheckedChanged += (_, _) => { if (box.IsChecked == true) selected.UnionWith(members); else selected.ExceptWith(members); onSelectionChanged(); };
            row.Children.Add(box);
        }
        else if (page == Page.Apps)
        {
            row.Children.Add(AppIconBox(item, 30));
        }

        var texts = Stack(2); Grid.SetColumn(texts, 1);
        texts.Children.Add(Text(item.Title, 13, Ink, true));
        var detail = groups.ContainsKey(item)
            ? members.Count + T(" fichiers · ", " files · ") + (!string.IsNullOrEmpty(item.Detail) ? item.Detail : item.Eligible ? T("À vérifier", "Review") : T("Lecture seule", "Read only"))
            : !string.IsNullOrEmpty(item.Detail) && page is Page.Dev or Page.Large ? $"{item.Detail} · {item.Path}" : item.Path;
        var pathText = Text(detail, 12, Muted); ToolTip.SetTip(pathText, item.Path); texts.Children.Add(pathText);
        if (item.Keeper != null)
        {
            var kept = Text(T("Conservé · ", "Keep · ") + item.Keeper, 12, Accent);
            ToolTip.SetTip(kept, item.Keeper); texts.Children.Add(kept);
        }
        row.Children.Add(texts);

        var size = Text(item.Size > 0 ? SizeOf(item.Size) : "", 12, Ink, true); Grid.SetColumn(size, 2); row.Children.Add(size);
        var btns = Stack(6, true); Grid.SetColumn(btns, 3);
        if (page == Page.Duplicates && item.GroupId != null)
            btns.Children.Add(Btn(T("Garder", "Keep"), () =>
            {
                if (scan?.SwapKeeper(item) == true) { selected.Remove(item); Paint(); }
            }));
        if (page == Page.Large)
            btns.Children.Add(Btn(T("Aperçu", "Preview"), () => _ = PreviewItemAsync(item)));

        var open = page switch
        {
            Page.Cache when groups.ContainsKey(item) => Btn("›", () => { cacheDetail = item.Title; offset = 0; Paint(); }),
            Page.Startup => Btn(item.Disabled ? T("Activer", "Enable") : T("Désactiver", "Disable"), () => _ = SwitchStartup(item)),
            Page.Apps => Btn(T("Gérer", "Manage") + " ↗", () => _ = Manage(item)),
            _ => Btn("↗", () => Open(item.IsDir ? item.Path : Path.GetDirectoryName(item.Path)!))
        };
        if (page < Page.Apps) ToolTip.SetTip(open, groups.ContainsKey(item) ? T("Examiner les fichiers", "Review files") : T("Ouvrir le dossier", "Open folder"));
        btns.Children.Add(open);
        row.Children.Add(btns);
        return row;
    }

    async Task PreviewItemAsync(Item item)
    {
        if (Program.Capture != null) return;
        var dialog = new Window
        {
            Title = T("Aperçu", "Preview"), Background = Bg, Width = 540, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, RequestedThemeVariant = RequestedThemeVariant
        };
        var panel = Stack(12); panel.Margin = new(22);
        if (item.Kind == LargeKind.Image && !item.IsDir && File.Exists(item.Path)
            && !PathExpander.IsReparsePoint(item.Path) && !PathExpander.HasReparsePointAncestor(item.Path) && item.Size <= 25L << 20)
        {
            try
            {
                using var stream = File.OpenRead(item.Path);
                var bmp = Bitmap.DecodeToWidth(stream, 480);
                panel.Children.Add(new Image { Source = bmp, MaxHeight = 260, Stretch = Stretch.Uniform });
            }
            catch { }
        }
        panel.Children.Add(Text(item.Title, 16, Ink, true));
        panel.Children.Add(Text($"{SizeOf(item.Size)}  ·  {item.Modified.ToLocalTime():g}", 13, Muted));
        if (!string.IsNullOrWhiteSpace(item.Detail)) panel.Children.Add(Note(item.Detail));
        if (item.Ollama is { } m)
            panel.Children.Add(Note(T($"Manifeste + {m.Exclusive.Length} couche(s) exclusive(s). Les couches partagées restent intactes.",
                $"Manifest + {m.Exclusive.Length} exclusive blob(s). Shared layers stay intact.")));
        panel.Children.Add(Note(item.Path));
        var actions = Stack(8, true);
        actions.Children.Add(Btn(T("Copier le chemin", "Copy path"), async () =>
        {
            if (Clipboard != null) await Clipboard.SetTextAsync(item.Path);
        }));
        actions.Children.Add(Btn(T("Ouvrir le dossier", "Open folder"), () => Open(item.IsDir ? item.Path : Path.GetDirectoryName(item.Path)!)));
        panel.Children.Add(Row(actions, Btn(T("Fermer", "Close"), () => dialog.Close(), true)));
        dialog.Content = panel;
        await dialog.ShowDialog(this);
    }

    async Task MoveSelectedAsync()
    {
        var batch = selected.Where(x => x.Page == Page.Large && x.Eligible && !x.IsDir && x.Ollama == null).ToArray();
        if (batch.Length == 0 || busy || Program.Capture != null || scan == null) return;
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            { AllowMultiple = false, Title = T("Choisir le dossier de destination", "Choose destination folder") });
        if (picked.Count != 1 || picked[0].TryGetLocalPath() is not string dest) return;
        dest = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dest));
        if (!ScanFiles.CanWalkRoot(dest) || batch.Any(x => Path.GetDirectoryName(x.Path) == dest))
        {
            status = T("Choisissez un autre dossier accessible en écriture.", "Choose a different writable folder."); Paint(); return;
        }
        if (!await Ask(T($"Déplacer {batch.Length} fichier(s) · {SizeOf(batch.Sum(x => x.Size))}", $"Move {batch.Length} file(s) · {SizeOf(batch.Sum(x => x.Size))}"),
            dest + "\n\n" + T("Chaque copie est vérifiée octet par octet avant d’envoyer l’original à la corbeille.", "Each copy is verified byte-for-byte before moving the original to Trash."),
            T("Déplacer", "Move"))) return;

        busy = true; status = T("Déplacement vérifié…", "Verified move…"); Paint();
        int moved = 0; long bytes = 0;
        try
        {
            foreach (var item in batch)
            {
                bool ok = await Task.Run(async () =>
                {
                    if (!Trash.Valid(home, item, settings.ExcludedPaths)) return false;
                    var copy = LinuxMover.CopyUnique(item.Path, dest);
                    if (!DuplicateFileVerifier.AreIdentical(item.Path, copy)) return false;
                    return await Trash.Move(home, item, settings.ExcludedPaths);
                });
                if (ok) { moved++; bytes += item.Size; }
            }
            status = $"{moved}/{batch.Length} · {SizeOf(bytes)} " + T("déplacés vers ", "moved to ") + Path.GetFileName(dest);
            if (moved > 0) settings.Totals.Add(new(DateTime.Now, moved, bytes));
            settings.History.Insert(0, $"{DateTime.Now:g}   ·   {status}");
            settings.History = settings.History.Take(50).ToList();
        }
        catch (Exception ex) { status = ex.Message; }
        finally { busy = false; scan = null; Go(Page.Home); Save(); }
    }

    async Task Confirm()
    {
        var batch = selected.ToArray();
        if (batch.Length == 0 || busy || Program.Capture != null || scan == null) return;
        if (!scan.Rows.ToHashSet().IsSupersetOf(batch)) return;
        var open = OperatingSystem.IsLinux() ? RunningApps.Busy(batch.Select(RunningApps.CacheId).OfType<string>()) : [];
        var skipped = batch.Where(x => RunningApps.CacheId(x) is { } id && open.Contains(id)).ToArray();
        batch = batch.Except(skipped).ToArray();
        if (batch.Length == 0)
        {
            status = T("Fermez d’abord : ", "Close first: ") + string.Join(", ", skipped.Select(x => x.Title).Distinct()); Paint(); return;
        }
        var dialog = new Window
        {
            Title = T("Confirmer", "Confirm"), Background = Bg, Width = 640, Height = 440,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, RequestedThemeVariant = RequestedThemeVariant
        };
        var box = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 18, Margin = new(22) };
        box.Children.Add(Note(T($"Déplacer {batch.Length} élément(s) dans la corbeille ? Vérifiez tous les chemins, y compris les sélections filtrées.",
            $"Move {batch.Length} item(s) to Trash? Review all paths, including hidden selections.")
            + (skipped.Length == 0 ? "" : T("\nIgnorés, application ouverte : ", "\nSkipped, app is open: ") + string.Join(", ", skipped.Select(x => x.Title).Distinct()))));
        var preview = new ListBox
        {
            ItemsSource = batch.Select(x => x.Path).ToList(),
            ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((path, _) => Note(path))
        };
        Grid.SetRow(preview, 1); box.Children.Add(preview);
        var buttons = Row(Btn(T("Annuler", "Cancel"), () => dialog.Close(false)),
            Btn(T("Déplacer dans la corbeille", "Move to Trash"), () => dialog.Close(true), true));
        Grid.SetRow(buttons, 2); box.Children.Add(buttons); dialog.Content = box;
        if (!await dialog.ShowDialog<bool>(this)) return;
        busy = true; status = T("Déplacement…", "Moving…"); Paint();
        long bytes = 0; int moved = 0;
        try
        {
            int done = 0;
            foreach (var item in batch)
            {
                if (await Task.Run(() => Trash.Move(home, item, settings.ExcludedPaths))) { bytes += item.Size; moved++; }
                if (++done % 25 == 0) { status = T("Déplacement", "Moving") + $" · {done}/{batch.Length}"; Paint(); }
            }
            status = $"{moved}/{batch.Length} · {SizeOf(bytes)} " + T("dans la corbeille", "in Trash");
            if (moved > 0) settings.Totals.Add(new(DateTime.Now, moved, bytes));
            settings.History.Insert(0, $"{DateTime.Now:g}   ·   {status}");
            settings.History = settings.History.Take(50).ToList();
        }
        catch (Exception ex) { status = ex.Message; }
        finally { busy = false; scan = null; Go(Page.Home); Save(); }
    }
}
