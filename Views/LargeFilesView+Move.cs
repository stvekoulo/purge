using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PurgeWin.Models;
using PurgeWin.Services;
using PurgeWin.Utilities;

namespace PurgeWin.Views;

public sealed partial class LargeFilesView
{
    private async void OnMoveClick(object sender, RoutedEventArgs e)
    {
        if (App.CurrentWindow == null || Store.IsCleaning || Store.IsScanning) return;
        var context = Store.CurrentScanContext;
        var selection = Store.LargeFileItems.Where(i => i.IsSelected).ToArray();
        if (selection.Length == 0) return;
        bool Current() => ReferenceEquals(context, Store.CurrentScanContext) && !Store.IsScanning && !Store.IsCleaning
            && selection.SequenceEqual(Store.LargeFileItems.Where(i => i.IsSelected));
        var sources = selection.Where(i => !i.IsOneDriveSynced
            && i.Category is not (LargeFileCategory.AiModel or LargeFileCategory.VirtualMachine)
            && (i.SpecialLabel == null || i.Category == LargeFileCategory.DiskImage))
            .Select(i => new LargeFileMover.Source(i.FullPath, i.Bytes, i.LastModified)).ToArray();
        try
        {
            if (sources.Length == 0)
            {
                await ShowMoveMessage(Loc.T("Sélectionnez des fichiers locaux ordinaires, hors OneDrive.",
                    "Select regular local files outside OneDrive."));
                return;
            }
            if (await FilePickers.FolderAsync() is not { Length: > 0 } destination || !Current()) return;
            var cloud = OneDriveScanner.GetOneDriveRoots();
            if (sources.Any(i => !LargeFileMover.Allowed(i.Path, destination, context.Scope, cloud)))
            {
                await ShowMoveMessage(Loc.T("Choisissez un dossier sur un autre volume NTFS local, hors OneDrive et des exclusions.",
                    "Choose a folder on another local NTFS volume outside OneDrive and excluded locations."));
                return;
            }
            var size = ByteFormatter.Format(sources.Sum(s => s.Length));
            var skipped = selection.Length - sources.Length;
            var prompt = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = Loc.T($"Déplacer {sources.Length} fichier{Loc.S(sources.Length)} · {size}", $"Move {sources.Length} file{Loc.S(sources.Length)} · {size}"),
                Content = new ScrollViewer { MaxHeight = 340, Content = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true,
                    Text = destination + "\n\n" + Loc.T(
                        $"Chaque copie sera vérifiée avant l’envoi de l’original à la Corbeille. Les doublons de nom seront renommés. Éléments ignorés : {skipped}.",
                        $"Each copy is verified before recycling its original. Name conflicts are renamed. Skipped items: {skipped}.")
                        + "\n\n" + string.Join("\n", sources.Select(i => i.Path))
                }},
                PrimaryButtonText = Loc.T("Déplacer", "Move"), CloseButtonText = Loc.T("Annuler", "Cancel"),
                DefaultButton = ContentDialogButton.Close
            };
            if (await prompt.OpenAsync() != ContentDialogResult.Primary || !Current()) return;
            var results = new List<LargeFileMover.Result>();
            using var cancel = Store.BeginCleaning();
            try
            {
                foreach (var item in sources)
                {
                    if (cancel.IsCancellationRequested || !ReferenceEquals(context, Store.CurrentScanContext)) break;
                    Store.CleaningLabel = $"{results.Count + 1}/{sources.Length} · {Path.GetFileName(item.Path)}";
                    results.Add(await Task.Run(() => LargeFileMover.Move(item, destination, context.Scope, cloud)));
                }
            }
            finally { Store.EndCleaning(); }
            int moved = results.Count(r => r.Error == null);
            if (results.Count > 0)
                AppData.AppendHistory(Store.History, new HistoryEntry
                {
                    Trigger = "transfer", Date = DateTime.Now, Destination = destination, ItemCount = moved,
                    FreedBytes = results.Zip(sources).Where(p => p.First.Error == null).Sum(p => p.Second.Length),
                    Moved = results.Where(r => r.Error == null).Select(r => $"{r.Original} → {r.Copy}").ToList(),
                    Skipped = results.Where(r => r.Error != null).Select(r => $"{r.Original} · {r.Error}").ToList()
                });
            if (ReferenceEquals(context, Store.CurrentScanContext) && moved > 0)
            {
                Store.InvalidateAnalysis();
                _ = Store.ScanEverythingAsync();
                Store.RefreshDisk();
            }
            await ShowMoveMessage(Loc.T($"{moved} sur {sources.Length} déplacé{Loc.S(moved)}", $"{moved} of {sources.Length} moved")
                + "\n\n" + string.Join("\n", results.Select(r => r.Error == null ? r.Copy : $"{r.Original} · {r.Error} {r.Copy}")));
        }
        catch (Exception ex) { App.LogCrash("Move", ex); await ShowMoveMessage(ex.Message); }
    }

    private Task ShowMoveMessage(string message) =>
        Dialogs.NoticeAsync(XamlRoot, Loc.T("Déplacer vers un autre disque", "Move to another drive"), message);
}
