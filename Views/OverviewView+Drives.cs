using Microsoft.UI.Xaml;
using PurgeWin.Utilities;

namespace PurgeWin.Views;

public sealed partial class OverviewView
{
    private void UpdateDiskBreakdown()
    {
        // Keep the volume's used/free boundary exact even with overlapping estimates.
        long remaining = Store.DiskUsed;
        GridLength Segment(long bytes)
        {
            long part = Math.Clamp(bytes, 0, remaining);
            remaining -= part;
            return new GridLength(part / (double)Math.Max(1, Store.DiskTotal), GridUnitType.Star);
        }
        ColCaches.Width = Segment(Store.CacheBytes);
        ColDev.Width = Segment(Store.DevBytes);
        ColLarge.Width = Segment(Store.LargeFileBytes);
        ColApps.Width = Segment(Store.InstalledAppBytes);
        ColLeftovers.Width = Segment(Store.LeftoverBytes);
        TxtRestOfDiskSize.Text = ByteFormatter.Format(remaining);
        TxtRestPercent.Text = ByteFormatter.Percent(remaining, Store.DiskTotal);
        ColRest.Width = Segment(remaining);
        ColFree.Width = new GridLength(Store.DiskFree / (double)Math.Max(1, Store.DiskTotal), GridUnitType.Star);
        TxtCachesPercent.Text = ByteFormatter.Percent(Store.CacheBytes, Store.DiskTotal);
        TxtDevPercent.Text = ByteFormatter.Percent(Store.DevBytes, Store.DiskTotal);
        TxtLargePercent.Text = ByteFormatter.Percent(Store.LargeFileBytes, Store.DiskTotal);
        TxtUninstallPercent.Text = ByteFormatter.Percent(Store.InstalledAppBytes, Store.DiskTotal);
        TxtLeftoverPercent.Text = ByteFormatter.Percent(Store.LeftoverBytes, Store.DiskTotal);
        TxtDiskBarHint.Text = Loc.T("Répartition estimée · Certaines catégories peuvent se recouper.",
            "Estimated breakdown · Some categories may overlap.");
    }
}
