using System.Diagnostics;

namespace PurgeWin.Services;

internal static class ChromeModels
{
    private static readonly string Root = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "Google");

    internal static IEnumerable<string> Folders()
    {
        foreach (var channel in new[] { "Chrome", "Chrome Beta", "Chrome Dev", "Chrome SxS" })
        foreach (var model in new[] { "OptGuideOnDeviceModel", "OptGuideManifestModel" })
            yield return Path.Combine(Root, channel, "User Data", model);
    }

    internal static bool CanRecycle(string path)
    {
        if (!PathScope.IsWithin(path, Root)) return true;
        if (!Folders().Any(folder => PathScope.IsWithin(path, folder))) return true;
        if (!Folders().Contains(path, StringComparer.OrdinalIgnoreCase) || !ScanFiles.CanWalkRoot(path)) return false;
        try
        {
            var running = Process.GetProcessesByName("chrome");
            foreach (var process in running) process.Dispose();
            if (running.Length > 0) return false;
            var pending = new Stack<DirectoryInfo>();
            pending.Push(new DirectoryInfo(path));
            while (pending.TryPop(out var dir))
            {
                foreach (var entry in dir.EnumerateFileSystemInfos())
                {
                    if ((entry.Attributes & FileAttributes.ReparsePoint) != 0 || !ScanFiles.IsLocal(entry.Attributes)) return false;
                    if (entry is DirectoryInfo child) pending.Push(child);
                    else
                    {
                        using var probe = File.Open(entry.FullName, FileMode.Open, FileAccess.Read, FileShare.None);
                    }
                }
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or System.ComponentModel.Win32Exception) { return false; }
    }
}
