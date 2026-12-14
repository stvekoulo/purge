using System.Security.Cryptography;

namespace PurgeWin.Services;

internal static class ScanFiles
{
    // Opening a placeholder to hash it can trigger a download.
    private const FileAttributes RecallOnOpen = (FileAttributes)0x00040000;
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x00400000;

    internal static bool IsLocal(FileAttributes attributes) =>
        (attributes & (FileAttributes.Offline | RecallOnOpen | RecallOnDataAccess)) == 0;

    internal static bool CanWalkRoot(string path) =>
        Directory.Exists(path) && !PathExpander.IsReparsePoint(path) && !PathExpander.HasReparsePointAncestor(path);

    // Directory enumeration is lazy. Handle failures during MoveNext as well as
    // opening the directory so an unreadable subtree doesn't lose its siblings.
    internal static IEnumerable<FileSystemInfo> Entries(DirectoryInfo folder, CancellationToken token,
        FileAttributes skip = FileAttributes.Hidden | FileAttributes.System)
    {
        token.ThrowIfCancellationRequested();
        IEnumerator<FileSystemInfo> iterator;
        try
        {
            iterator = folder.EnumerateFileSystemInfos("*", new EnumerationOptions
            {
                IgnoreInaccessible = true, AttributesToSkip = skip
            }).GetEnumerator();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { yield break; }
        using (iterator)
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                FileSystemInfo entry;
                try
                {
                    if (!iterator.MoveNext()) yield break;
                    entry = iterator.Current;
                    if (!IsLocal(entry.Attributes) || PathExpander.IsReparseLink(entry)) continue;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { yield break; }
                yield return entry;
            }
        }
    }

    internal static string? Hash(string path, long expectedLength, bool sample, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || !IsLocal(file.Attributes) || PathExpander.IsReparseLink(file)
                || PathExpander.HasReparsePointAncestor(path)) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length != expectedLength) return null;
            if (sample)
            {
                const int block = 8192;
                Span<byte> bytes = stackalloc byte[(int)Math.Min(expectedLength, 2 * block)];
                int first = Math.Min(bytes.Length, block);
                stream.ReadExactly(bytes[..first]);
                stream.Position = expectedLength - (bytes.Length - first);
                stream.ReadExactly(bytes[first..]);
                return Convert.ToHexString(SHA256.HashData(bytes));
            }
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[65536];
            int count;
            while ((count = stream.Read(buffer)) > 0)
            {
                token.ThrowIfCancellationRequested();
                sha.AppendData(buffer, 0, count);
            }
            return Convert.ToHexString(sha.GetHashAndReset());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }
}
