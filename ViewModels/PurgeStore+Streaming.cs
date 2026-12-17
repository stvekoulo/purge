using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using PurgeWin.Models;
using PurgeWin.Services;

namespace PurgeWin.ViewModels;

/// Items shown while a scan is still running, and the selection changes they raise.
public sealed partial class PurgeStore
{
    private Action<T> StreamLive<T>(ObservableCollection<T> collection, ScanContext context, Action refilter, Action<T>? attach = null)
    {
        long lastTick = 0;
        var buffer = new List<T>();
        return item =>
        {
            List<T>? batch = null;
            lock (buffer)
            {
                buffer.Add(item);
                long now = Environment.TickCount64;
                if (now - lastTick >= 220)
                {
                    lastTick = now;
                    batch = [..buffer];
                    buffer.Clear();
                }
            }
            if (batch is null) return;
            OnUi(() =>
            {
                if (!_scopeSession.IsCurrent(context)) return;
                foreach (var entry in batch)
                {
                    attach?.Invoke(entry);
                    collection.Add(entry);
                }
                refilter(); // only the list being scanned
                NotifyTotals();
            });
        };
    }

    // A streamed item can also occur in the final snapshot. Subscribe only once.
    private void AttachCacheItem(CacheItem item) => WatchSelection(item, CacheSelectionChanged);
    private void AttachDevItem(DevItem item) => WatchSelection(item, DevSelectionChanged);
    private void AttachLargeFileItem(LargeFileItem item) => WatchSelection(item, LargeSelectionChanged);

    private static void WatchSelection(ObservableObject item, System.ComponentModel.PropertyChangedEventHandler handler)
    {
        item.PropertyChanged -= handler;
        item.PropertyChanged += handler;
    }

    private void CacheSelectionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CacheItem.IsSelected)) NotifySelection();
    }

    private void DevSelectionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DevItem.IsSelected)) NotifyDevSelection();
    }

    private void LargeSelectionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (!_updatingLargeSelection && e.PropertyName == nameof(LargeFileItem.IsSelected)) NotifyLargeSelection();
    }
}
