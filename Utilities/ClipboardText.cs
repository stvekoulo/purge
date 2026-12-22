using System.Runtime.InteropServices;
using Windows.ApplicationModel.DataTransfer;

namespace PurgeWin.Utilities;

internal static class ClipboardText
{
    /// Another app can hold the clipboard for a moment: that must not close Purge.
    public static bool Copy(string text)
    {
        var data = new DataPackage();
        data.SetText(text);
        try { Clipboard.SetContent(data); return true; }
        catch (COMException ex) { App.LogCrash("Clipboard", ex); return false; }
    }
}
