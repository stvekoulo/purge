using System.Runtime.InteropServices;

namespace PurgeWin.Services;

// Platform hooks for the exact same traversal and duplicate checks as WinUI.
internal static class PathScope
{
    public static string? Normalize(string path) =>
        Path.IsPathFullyQualified(path) ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)) : null;
}

internal static class PathExpander
{
    public static bool IsReparsePoint(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch { return true; }
    }

    public static bool HasReparsePointAncestor(string path)
    {
        for (var p = Directory.GetParent(path); p != null; p = p.Parent)
            if (IsReparsePoint(p.FullName)) return true;
        return false;
    }

    // Avoid opening sockets, devices and FIFOs, including during hashing.
    public static bool IsReparseLink(FileSystemInfo entry) =>
        (entry.Attributes & FileAttributes.ReparsePoint) != 0 ||
        (OperatingSystem.IsLinux() && !UnixFile.TryRead(entry.FullName, out _));
}

[StructLayout(LayoutKind.Explicit, Size = 256)]
internal struct UnixFile
{
    [FieldOffset(0)] public uint Mask;
    [FieldOffset(16)] public uint Links;
    [FieldOffset(20)] public uint Owner;
    [FieldOffset(28)] public ushort Mode;
    [FieldOffset(32)] public ulong Inode;
    [FieldOffset(136)] public uint Major;
    [FieldOffset(140)] public uint Minor;
    [FieldOffset(144)] public ulong Mount;
    [DllImport("libc", EntryPoint = "statx")]
    private static extern int Stat(int fd, string path, int flags, uint mask, out UnixFile data);
    [DllImport("libc")] public static extern uint geteuid();

    public static bool TryRead(string path, out UnixFile data)
    {
        data = default;
        if (!OperatingSystem.IsLinux()) return true;
        return Stat(-100, path, 0x100, 0x17ff, out data) == 0 &&
            (data.Mask & 0x110f) == 0x110f && (data.Mode & 0xf000) is 0x8000 or 0x4000;
    }
}
