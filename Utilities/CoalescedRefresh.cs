using Microsoft.UI.Dispatching;

namespace PurgeWin.Utilities;

/// One scan step raises a dozen store properties: the view refreshes once for all of them.
internal sealed class CoalescedRefresh(DispatcherQueue queue, Action refresh)
{
    private int _queued;

    public void Request()
    {
        if (Interlocked.Exchange(ref _queued, 1) == 1) return;
        if (!queue.TryEnqueue(() => { Volatile.Write(ref _queued, 0); refresh(); })) Volatile.Write(ref _queued, 0);
    }
}
