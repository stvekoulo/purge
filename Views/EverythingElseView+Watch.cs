using PurgeWin.Services;
using PurgeWin.Utilities;

namespace PurgeWin.Views;

public sealed partial class EverythingElseView
{
    private FileSystemWatcher? _watch;
    private CancellationTokenSource? _refresh;
    private long _change;

    private void StopWatching()
    {
        _watch?.Dispose();
        _watch = null;
        _refresh?.Cancel();
        _refresh?.Dispose();
        _refresh = null;
    }

    private void WatchFolder(string? path)
    {
        StopWatching();
        if (path == null || !ScanFiles.CanWalkRoot(path)) return;
        try
        {
            var dispatcher = DispatcherQueue;
            var watcher = _watch = new FileSystemWatcher(path)
            {
                // Direct children only: below C:\Users something always changes, and every
                // event restarted a full measurement of the folder.
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName |
                    NotifyFilters.Size | NotifyFilters.LastWrite
            };
            watcher.Created += Changed;
            watcher.Changed += Changed;
            watcher.Deleted += Changed;
            watcher.Renamed += Changed;
            watcher.Error += (_, _) => QueueRefresh(watcher, dispatcher);
            watcher.EnableRaisingEvents = true;
            void Changed(object sender, FileSystemEventArgs e) => QueueRefresh(watcher, dispatcher);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            StopWatching();
        }
    }

    private void QueueRefresh(FileSystemWatcher watcher, Microsoft.UI.Dispatching.DispatcherQueue dispatcher)
    {
        var version = Interlocked.Increment(ref _change);
        dispatcher.TryEnqueue(async () =>
        {
            if (version != Interlocked.Read(ref _change) || watcher != _watch || _path == null) return;
            _refresh?.Cancel();
            _refresh?.Dispose();
            var cancel = _refresh = CancellationTokenSource.CreateLinkedTokenSource(Store.CurrentScanContext.Token);
            var token = cancel.Token;
            string path = _path;
            try
            {
                await Task.Delay(650, token);
                while (_busy) await Task.Delay(150, token);
                var entries = await FolderExplorer.ReadAsync(path, Store.CurrentScanContext.Scope, token);
                if (token.IsCancellationRequested || watcher != _watch || path != _path) return;
                var selected = _selected?.Id;
                _entries = entries;
                _selected = entries.FirstOrDefault(i => i.Id == selected) ?? entries.FirstOrDefault();
                _loadFailed = false;
                RefreshEntries();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested || watcher != _watch) return;
                _loadFailed = true;
                FolderStatus.Text = Loc.T("Impossible d’actualiser le dossier.", "Could not refresh this folder.");
                App.LogCrash("Folder refresh", ex);
            }
        });
    }
}
