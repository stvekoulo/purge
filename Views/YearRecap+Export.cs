using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;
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

        if (App.CurrentWindow == null) throw new InvalidOperationException();
        var picker = new FileSavePicker
        {
            SuggestedFileName = $"Purge-{year}",
            SuggestedStartLocation = PickerLocationId.PicturesLibrary
        };
        picker.FileTypeChoices.Add("PNG", new List<string> { ".png" });
        picker.DefaultFileExtension = ".png";
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.CurrentWindow));
        var file = await picker.PickSaveFileAsync();
        if (file == null) return false;
        using var reader = new DataReader(stream.GetInputStreamAt(0));
        var length = checked((uint)stream.Size);
        if (await reader.LoadAsync(length) != length) throw new IOException();
        await FileIO.WriteBufferAsync(file, reader.ReadBuffer(length));
        return true;
    }
}
