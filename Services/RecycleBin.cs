using System.Runtime.InteropServices;
using PurgeWin.Utilities;

namespace PurgeWin.Services;

/// Moves files to the Recycle Bin through the shell, never deleting for good.
/// Supports x64, ARM64 (natural packing) and x86 (1-byte packing per shellapi.h).
public static partial class RecycleBin
{
    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;
    private const ushort FOF_WANTNUKEWARNING = 0x4000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT64
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
    private struct SHFILEOPSTRUCT32
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SHQUERYRBINFO64
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct SHQUERYRBINFO32
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", EntryPoint = "SHFileOperationW", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation64(ref SHFILEOPSTRUCT64 op);

    [DllImport("shell32.dll", EntryPoint = "SHFileOperationW", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation32(ref SHFILEOPSTRUCT32 op);

    [DllImport("shell32.dll", EntryPoint = "SHQueryRecycleBinW", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin64(string? rootPath, ref SHQUERYRBINFO64 info);

    [DllImport("shell32.dll", EntryPoint = "SHQueryRecycleBinW", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin32(string? rootPath, ref SHQUERYRBINFO32 info);

    /// Main window: any shell prompt is owned by it instead of hiding behind the app.
    public static IntPtr Owner { get; set; }

    /// Returns null on success, or a short reason. <paramref name="size"/> is the
    /// measured size when the caller already has it.
    public static string? MoveToRecycleBin(string path, long size = -1)
    {
        // Maintenance and reset also reach the shell directly. Recheck here
        // after potentially lengthy sizing, even for prevalidated targets.
        var full = DeletionSafetyPolicy.NormalizeTarget(path);
        if (full is null || DeletionSafetyPolicy.IsProtected(full))
            return DeletionSafetyPolicy.Describe(DeletionDecision.ProtectedLocation);
        if (PathExpander.HasReparsePointAncestor(full) || PathExpander.IsReparsePoint(full))
            return DeletionSafetyPolicy.Describe(DeletionDecision.ReparsePoint);
        path = full;
        if (size < 0)
            size = FolderSizing.MeasureEntry(Directory.Exists(full) ? new DirectoryInfo(full) : new FileInfo(full));
        if (CannotRecycle(full, size) is { } refused) return refused;
        DateTime? before = Directory.Exists(full) ? Directory.GetCreationTimeUtc(full) : null;
        const ushort flags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_WANTNUKEWARNING | FOF_NOERRORUI | FOF_SILENT;
        int result;
        bool aborted;
        if (IntPtr.Size == 8)
        {
            var op = new SHFILEOPSTRUCT64 { hwnd = Owner, wFunc = FO_DELETE, pFrom = path + "\0\0", fFlags = flags };
            result = SHFileOperation64(ref op);
            aborted = op.fAnyOperationsAborted;
        }
        else
        {
            var op = new SHFILEOPSTRUCT32 { hwnd = Owner, wFunc = FO_DELETE, pFrom = path + "\0\0", fFlags = flags };
            result = SHFileOperation32(ref op);
            aborted = op.fAnyOperationsAborted;
        }

        if (aborted) return Loc.T("Annulé : l’élément ne pouvait pas aller dans la Corbeille",
            "Cancelled: the item could not go to the Recycle Bin");
        // Do not claim success just because the original path disappeared:
        // Windows may have completed only part of a failing shell operation.
        if (result != 0) return Loc.T($"Impossible de déplacer (code 0x{result:X})", $"Could not move (code 0x{result:X})");
        // A running app (Chromium, Electron) may recreate an empty cache folder at once:
        // a different creation time means the original did go to the Recycle Bin.
        if (File.Exists(path) || (Directory.Exists(path) && Directory.GetCreationTimeUtc(path) == before))
            return Loc.T("Utilisé par une application ouverte : en partie conservé", "In use by an open app: partly kept");
        return null;
    }

    /// The shell silently falls back to a permanent delete (or a prompt) when an
    /// item cannot be recycled. Refuse such items before calling it.
    internal static string? CannotRecycle(string path, long size)
    {
        try
        {
            var root = Path.GetPathRoot(path);
            var drive = root is null ? null : new DriveInfo(root);
            if (drive is null || drive.DriveType != DriveType.Fixed)
                return Loc.T("Pas de Corbeille sur ce lecteur : ignoré", "No Recycle Bin on this drive: skipped");
            var (nuke, maxMb) = BinSettings(root!);
            if (nuke) return Loc.T("Corbeille désactivée sur ce lecteur : ignoré", "Recycle Bin disabled on this drive: skipped");
            // Without a per-volume setting Windows reserves about 5 % of the volume.
            long capacity = maxMb > 0 ? maxMb * 1024L * 1024 : drive.TotalSize / 20;
            if (size > capacity)
                return Loc.T("Trop volumineux pour la Corbeille : ignoré", "Too large for the Recycle Bin: skipped");
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return Loc.T("Lecteur indisponible : ignoré", "Drive unavailable: skipped");
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "GetVolumeNameForVolumeMountPointW", CharSet = CharSet.Unicode)]
    private static extern bool GetVolumeName(string mountPoint, char[] volumeName, int length);

    private static (bool Nuke, long MaxMb) BinSettings(string root)
    {
        var buffer = new char[64];
        if (!GetVolumeName(root.EndsWith('\\') ? root : root + "\\", buffer, buffer.Length)) return (false, 0);
        var volume = new string(buffer).TrimEnd('\0');
        int start = volume.IndexOf('{'), end = volume.IndexOf('}');
        if (start < 0 || end < start) return (false, 0);
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\" + volume[start..(end + 1)]);
        return (key?.GetValue("NukeOnDelete") is int n && n == 1, key?.GetValue("MaxCapacity") is int mb ? mb : 0);
    }

    /// Bytes already in the Recycle Bin across all drives (sidebar summary).
    public static long Size(string? rootPath = null)
    {
        if (IntPtr.Size == 8)
        {
            var info = new SHQUERYRBINFO64 { cbSize = Marshal.SizeOf<SHQUERYRBINFO64>() };
            return SHQueryRecycleBin64(rootPath, ref info) == 0 ? info.i64Size : 0;
        }
        else
        {
            var info = new SHQUERYRBINFO32 { cbSize = Marshal.SizeOf<SHQUERYRBINFO32>() };
            return SHQueryRecycleBin32(rootPath, ref info) == 0 ? info.i64Size : 0;
        }
    }

    public static long Count(string rootPath)
    {
        if (IntPtr.Size == 8)
        {
            var info = new SHQUERYRBINFO64 { cbSize = Marshal.SizeOf<SHQUERYRBINFO64>() };
            return SHQueryRecycleBin64(rootPath, ref info) == 0 ? info.i64NumItems : 0;
        }
        var small = new SHQUERYRBINFO32 { cbSize = Marshal.SizeOf<SHQUERYRBINFO32>() };
        return SHQueryRecycleBin32(rootPath, ref small) == 0 ? small.i64NumItems : 0;
    }
}
