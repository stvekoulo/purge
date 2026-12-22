using Microsoft.Windows.Storage.Pickers;

namespace PurgeWin.Utilities;

/// The Windows.Storage pickers fail when Purge runs as administrator; these work in both cases.
internal static class FilePickers
{
    public static async Task<string?> FolderAsync()
    {
        if (App.CurrentWindow is not { } window) return null;
        return (await new FolderPicker(window.AppWindow.Id).PickSingleFolderAsync())?.Path;
    }

    public static async Task<string?> SavePngAsync(string name)
    {
        if (App.CurrentWindow is not { } window) return null;
        var picker = new FileSavePicker(window.AppWindow.Id)
        {
            SuggestedFileName = name, SuggestedStartLocation = PickerLocationId.PicturesLibrary, DefaultFileExtension = ".png"
        };
        picker.FileTypeChoices.Add("PNG", [".png"]);
        return (await picker.PickSaveFileAsync())?.Path;
    }
}
