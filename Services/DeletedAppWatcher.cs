using Microsoft.Win32;

namespace PurgeWin.Services;

internal sealed record DeletedApp(string Key, string Name, string[] Paths);
internal sealed record DeletedAppFolder(string Path, long Bytes, DateTime Changed, DateTime Created);

/// In-memory, per-scope observation only. A stale scan cannot seed a removal
/// unless the registration was actually present while monitoring was enabled.
internal sealed class DeletedAppWatcher
{
    private const string Uninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
    private static readonly (RegistryHive Hive, RegistryView View)[] Roots =
    [
        (RegistryHive.CurrentUser, RegistryView.Default),
        (RegistryHive.LocalMachine, RegistryView.Registry64),
        (RegistryHive.LocalMachine, RegistryView.Registry32)
    ];

    private readonly Dictionary<string, DeletedApp> _seen = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _missing = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DeletedApp> _pending = new(StringComparer.OrdinalIgnoreCase);

    internal DeletedApp? Next => _pending.Values.FirstOrDefault();
    internal void Dismiss(string key) => _pending.Remove(key);

    // Called on the window dispatcher, with complete snapshots only.
    internal void Observe(IReadOnlyList<DeletedApp> scanned, IReadOnlySet<string> registered)
    {
        foreach (string key in registered)
        {
            _missing.Remove(key);
            _pending.Remove(key);
            _seen.Remove(key);
        }
        foreach (var app in scanned)
            if (registered.Contains(app.Key)) _seen[app.Key] = app;

        foreach (var (key, app) in _seen.ToArray())
        {
            if (registered.Contains(key) || _missing.Add(key)) continue;
            _pending[key] = app;
            _seen.Remove(key);
            _missing.Remove(key);
        }
    }

    internal static HashSet<string> ReadKeys(CancellationToken token)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (hive, view) in Roots)
        {
            token.ThrowIfCancellationRequested();
            using var registry = RegistryKey.OpenBaseKey(hive, view);
            using var root = registry.OpenSubKey(Uninstall);
            if (root != null) keys.UnionWith(root.GetSubKeyNames());
        }
        return keys;
    }

    internal static DeletedAppFolder[] Review(DeletedApp app, PathScope scope, CancellationToken token)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] roots = [Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                          Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)];
        var result = new List<DeletedAppFolder>();
        foreach (var path in app.Paths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            token.ThrowIfCancellationRequested();
            if (!PathScope.IsWithin(path, home) || !scope.CanDelete(path)
                || !roots.Contains(Path.GetDirectoryName(path), StringComparer.OrdinalIgnoreCase)
                || !Path.GetFileName(path).Equals(app.Name, StringComparison.OrdinalIgnoreCase)
                || DeletionSafetyPolicy.IsProtected(path) || DeletionSafetyPolicy.IsSystemPath(path)
                || !ScanFiles.CanWalkRoot(path)) continue;
            var folder = new DirectoryInfo(path);
            if ((folder.Attributes & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0
                || !ScanFiles.IsLocal(folder.Attributes)) continue;
            var (bytes, changed) = FolderSizing.Measure(path, token);
            if (bytes > 0) result.Add(new(path, bytes, changed, folder.CreationTimeUtc));
        }
        if (result.Count == 0 || HasOwner(app, token)) return [];
        return result.ToArray();
    }

    // Recheck every Windows registration, including ones on another drive and
    // newly installed versions with different keys. Failed reads abort review.
    private static bool HasOwner(DeletedApp app, CancellationToken token)
    {
        string name = Normalize(app.Name);
        if (name.Length < 4) return true;
        foreach (var (hive, view) in Roots)
        {
            using var registry = RegistryKey.OpenBaseKey(hive, view);
            using var root = registry.OpenSubKey(Uninstall);
            if (root == null) continue;
            foreach (var key in root.GetSubKeyNames())
            {
                token.ThrowIfCancellationRequested();
                if (key.Equals(app.Key, StringComparison.OrdinalIgnoreCase)) return true;
                using var sub = root.OpenSubKey(key);
                if (sub == null) return true;
                foreach (var field in new[] { "DisplayName", "Publisher" })
                {
                    if (sub.GetValue(field) is not string value) continue;
                    var owner = Normalize(value);
                    if (owner.Length >= 3 && (owner.Contains(name) || name.Contains(owner))) return true;
                }
                if (sub.GetValue("InstallLocation") is string location)
                {
                    var installed = location.Trim('"', ' ');
                    if (app.Paths.Any(p => PathScope.IsWithin(p, installed) || PathScope.IsWithin(installed, p)))
                        return true;
                }
            }
        }
        return false;
    }

    private static string Normalize(string text) =>
        new(text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
}
