using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace PurgeWin.Services;

public enum GitWorktreeState { Clean, Dirty, Registered, Unknown, Locked }

/// A registered checkout, ambiguous metadata or a failed Git check must never
/// become eligible for direct cleanup. Called during scan and again before moving.
public static class GitWorktreeInspector
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static GitWorktreeState Inspect(string directory, PathScope? scope = null, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            if (PathScope.Normalize(directory) is not { } current || !ScanFiles.CanWalkRoot(current))
                return GitWorktreeState.Unknown;

            // A full clone (.git directory) has history of its own. Only inspect
            // the small, regular .git files used by linked worktrees.
            var marker = Path.Combine(current, ".git");
            var admin = ReadPointer(marker, "gitdir: ", scope);
            if (admin == null || !ScanFiles.CanWalkRoot(admin)
                || !string.Equals(Path.GetFileName(Path.GetDirectoryName(admin)), "worktrees", StringComparison.OrdinalIgnoreCase))
                return GitWorktreeState.Unknown;
            if (IsLocked(admin)) return GitWorktreeState.Locked;
            var otherMarker = ReadPointer(Path.Combine(admin, "gitdir"), "", scope);
            if (otherMarker == null || !Path.GetFileName(otherMarker).Equals(".git", StringComparison.OrdinalIgnoreCase)
                || !File.Exists(otherMarker)) return GitWorktreeState.Unknown;
            bool registered = marker.Equals(otherMarker, StringComparison.OrdinalIgnoreCase);
            if (!registered)
            {
                // A stale path or a removed drive may be repairable. Require a
                // live checkout which points back to this same admin folder.
                var other = ReadPointer(otherMarker, "gitdir: ", scope);
                if (!admin.Equals(other, StringComparison.OrdinalIgnoreCase)) return GitWorktreeState.Unknown;
                // Short DOS names and alternate drive mappings can spell the
                // very same checkout differently. Require distinct file IDs.
                using var ours = File.OpenHandle(marker);
                using var theirs = File.OpenHandle(otherMarker);
                if (!TryIdentity(ours, out var a) || !TryIdentity(theirs, out var b))
                    return GitWorktreeState.Unknown;
                if (a.Equals(b)) return GitWorktreeState.Registered;
            }

            var status = RunGit(current, token, "status", "--porcelain=v1", "--untracked-files=normal");
            if (status is null) return GitWorktreeState.Unknown;
            if (status.Length > 0) return GitWorktreeState.Dirty;
            if (registered) return GitWorktreeState.Registered;

            var listing = RunGit(current, token, "worktree", "list", "--porcelain", "-z");
            if (listing == null || !listing.EndsWith('\0')) return GitWorktreeState.Unknown;
            var paths = listing.Split('\0').Where(line => line.StartsWith("worktree ", StringComparison.Ordinal))
                .Select(line => PathScope.Normalize(line[9..])).ToList();
            if (paths.Count == 0 || paths.Any(p => p == null)) return GitWorktreeState.Unknown;
            if (paths.Any(p => current.Equals(p, StringComparison.OrdinalIgnoreCase))) return GitWorktreeState.Registered;
            var recordedRoot = Path.GetDirectoryName(otherMarker);
            if (!paths.Any(p => string.Equals(p, recordedRoot, StringComparison.OrdinalIgnoreCase)))
                return GitWorktreeState.Unknown;
            return IsLocked(admin) ? GitWorktreeState.Locked : GitWorktreeState.Clean;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or System.ComponentModel.Win32Exception or ArgumentException or NotSupportedException)
        {
            return GitWorktreeState.Unknown;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileIdentity
    {
        public ulong Volume;
        public ulong Low;
        public ulong High;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int informationClass,
        out FileIdentity identity, uint bufferSize);

    private static bool TryIdentity(SafeFileHandle handle, out FileIdentity identity) =>
        GetFileInformationByHandleEx(handle, 18 /* FileIdInfo */, out identity, (uint)Marshal.SizeOf<FileIdentity>())
        && (identity.Low != 0 || identity.High != 0);

    private static bool IsLocked(string admin) =>
        Path.Exists(Path.Combine(admin, "locked")) || Path.Exists(Path.Combine(admin, "index.lock"))
        || Path.Exists(Path.Combine(admin, "HEAD.lock")) || Path.Exists(Path.Combine(admin, "rebase-merge"))
        || Path.Exists(Path.Combine(admin, "rebase-apply")) || Path.Exists(Path.Combine(admin, "MERGE_HEAD"));

    private static string? ReadPointer(string file, string prefix, PathScope? scope)
    {
        if (scope?.Allows(file) == false || PathExpander.HasReparsePointAncestor(file)) return null;
        var info = new FileInfo(file);
        if (!info.Exists || info.Length is <= 0 or > 32768 || !ScanFiles.IsLocal(info.Attributes)
            || info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
        using var stream = info.OpenRead();
        if (stream.Length != info.Length) return null;
        byte[] bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        string line = StrictUtf8.GetString(bytes).TrimEnd('\r', '\n');
        if (!line.StartsWith(prefix, StringComparison.Ordinal) || line.Length == prefix.Length
            || line.Contains('\n') || line.Contains('\r')) return null;
        var path = Path.GetFullPath(line[prefix.Length..], info.DirectoryName!);
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || scope?.Allows(path) == false) return null;
        return PathScope.Normalize(path);
    }

    private static string? RunGit(string directory, CancellationToken token, params string[] args)
    {
        token.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo("git")
        {
            UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = StrictUtf8,
            RedirectStandardOutput = true, RedirectStandardError = true,
        };
        start.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GIT_NO_LAZY_FETCH"] = "1";
        start.Environment["GIT_ALLOW_PROTOCOL"] = "";
        foreach (string key in new[] { "GIT_DIR", "GIT_WORK_TREE", "GIT_COMMON_DIR", "GIT_INDEX_FILE" })
            start.Environment.Remove(key);
        foreach (var arg in new[] { "-C", directory, "-c", "core.fsmonitor=false" }.Concat(args))
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start);
        if (process == null) return null;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        var elapsed = Stopwatch.StartNew();
        while (!process.WaitForExit(100))
        {
            if (elapsed.ElapsedMilliseconds < 3000 && !token.IsCancellationRequested) continue;
            process.Kill(entireProcessTree: true);
            token.ThrowIfCancellationRequested();
            return null;
        }
        token.ThrowIfCancellationRequested();
        if (process.ExitCode != 0 || !string.IsNullOrWhiteSpace(errors.GetAwaiter().GetResult())) return null;
        return output.GetAwaiter().GetResult();
    }
}
