using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using PurgeWin.Utilities;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace PurgeWin.Views;

internal static partial class YearRecap
{
    private static async Task<bool> ExportCardAsync(FrameworkElement card, int year, bool copy)
    {
        // Render just the fixed-size preview, never the enclosing dialog:
        // private history details and controls are siblings of the card.
        card.UpdateLayout();
        var bitmap = new RenderTargetBitmap();
        if (card.ActualHeight <= 0 || card.ActualWidth <= 0) throw new InvalidOperationException();
        await bitmap.RenderAsync(card, 1080, (int)Math.Round(1080 * card.ActualHeight / card.ActualWidth));
        var pixels = await bitmap.GetPixelsAsync();
        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96, 96, pixels.ToArray());
        await encoder.FlushAsync();
        stream.Seek(0);
        if (copy)
        {
            var data = new DataPackage();
            data.SetBitmap(RandomAccessStreamReference.CreateFromStream(stream));
            var options = new ClipboardContentOptions { IsAllowedInHistory = false, IsRoamable = false };
            if (!Clipboard.SetContentWithOptions(data, options)) throw new InvalidOperationException();
            Clipboard.Flush();
            return true;
        }

        if (await FilePickers.SavePngAsync($"Purge-{year}") is not { Length: > 0 } path) return false;
        await using var file = File.Create(path);
        await stream.AsStreamForRead().CopyToAsync(file);
        return true;
    }
}
