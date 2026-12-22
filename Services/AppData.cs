using System.Text.Json;
using System.Text.Json.Serialization;
using System.Globalization;
using PurgeWin.Models;
using PurgeWin.Utilities;

namespace PurgeWin.Services;

/// Port of AppSupportFolder: everything Purge keeps lives in
/// %LOCALAPPDATA%\Purge. Nothing is uploaded.
public static class AppData
{
    public static string Folder
    {
        get
        {
#if PURGE_UX_TEST
            var testRoot = Environment.GetEnvironmentVariable("PURGE_TEST_DATA_ROOT");
            if (!string.IsNullOrWhiteSpace(testRoot) && Path.IsPathFullyQualified(testRoot))
            {
                Directory.CreateDirectory(testRoot!);
                return testRoot!;
            }
#endif
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Purge");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private static readonly object IoLock = new();
    private const int MaxHistoryEntries = 100;
    private const int MaxPathsPerHistoryEntry = 50;

    public static T Load<T>(string name) where T : new()
    {
        lock (IoLock)
        {
            return JsonFile.Read<T>(Path.Combine(Folder, name), Log);
        }
    }

    /// Best-effort line in %LOCALAPPDATA%\Purge\errors.log (next to crash.log).
    internal static void Log(string message)
    {
        try { File.AppendAllText(Path.Combine(Folder, "errors.log"), $"{DateTime.Now:O} {message}{Environment.NewLine}"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // Manual and scheduled cleanups run in different processes. Merge with
    // the current file before appending, not the snapshot from application start.
    public static void AppendHistory(HistoryLog history, HistoryEntry entry)
    {
        using var gate = new Mutex(false, @"Local\PurgeWin_History");
        try
        {
            if (!gate.WaitOne(TimeSpan.FromSeconds(5)))
            {
                Log("History entry lost: another Purge process kept the history busy.");
                return;
            }
        }
        catch (AbandonedMutexException) { }
        try
        {
            var current = Load<HistoryLog>("history.json");
            current.Entries ??= [];
            current.Archive ??= [];
            current.Entries.Insert(0, entry);
            Save("history.json", current);
            history.Entries = current.Entries;
            history.Archive = current.Archive;
        }
        finally { gate.ReleaseMutex(); }
    }

    public static void Save<T>(string name, T value)
    {
        lock (IoLock)
        {
            var tmp = Path.Combine(Folder, $"{name}.tmp-{Guid.NewGuid():N}");
            try
            {
                if (value is HistoryLog log)
                {
                    if (log.Entries.Count > MaxHistoryEntries)
                    {
                        foreach (var old in log.Entries.Skip(MaxHistoryEntries))
                            log.Archive.Add(CleanupSummary.From(old));
                        log.Entries.RemoveRange(MaxHistoryEntries, log.Entries.Count - MaxHistoryEntries);
                    }
                    foreach (var entry in log.Entries)
                    {
                        entry.Moved ??= [];
                        entry.Skipped ??= [];
                        entry.SkippedCount = Math.Max(entry.SkippedCount, entry.Skipped.Count);
                        if (entry.Moved.Count > MaxPathsPerHistoryEntry)
                            entry.Moved.RemoveRange(MaxPathsPerHistoryEntry, entry.Moved.Count - MaxPathsPerHistoryEntry);
                        if (entry.Skipped.Count > MaxPathsPerHistoryEntry)
                            entry.Skipped.RemoveRange(MaxPathsPerHistoryEntry, entry.Skipped.Count - MaxPathsPerHistoryEntry);
                    }
                }
                var path = Path.Combine(Folder, name);
                File.WriteAllText(tmp, JsonSerializer.Serialize(value, Json));
                File.Move(tmp, path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                Log($"{name} could not be saved: {ex.Message}"); // disk full or locked: keep the previous file
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }
    }
}

public sealed class AppSettings
{
    /// "system", "light" or "dark" (AppearanceMode).
    public string Appearance { get; set; } = "system";
    /// "fr" or "en".
    /// Empty until the user picks one: follows the Windows display language.
    public string Language { get; set; } = "";
    /// "ALL" or a drive root like "C:\\", "D:\\", "E:\\".
    public string SelectedDrive { get; set; } = DriveVolumeItem.AllDrivesKey;
    public List<string> ExcludedPaths { get; set; } = [];
    public List<string> CustomProjectRoots { get; set; } = [];
    public List<string> CustomLargeFileRoots { get; set; } = [];
    public bool ReviewDeletedApps { get; set; }
    public string ScheduledPlanId { get; set; } = "";
    /// "off", "weekly", "monthly", "quarterly", "custom"
    public string ScheduledFrequency { get; set; } = "off";
    public int CustomIntervalAmount { get; set; } = 2;
    public string CustomIntervalUnit { get; set; } = "week";
    public DateOnly CustomIntervalStart { get; set; }
    /// Minimum days untouched for project build folders (0 = all, 30, 90, 180, 365).
    public int StaleProjectDays { get; set; } = 0;
    public bool AutoCheckUpdates { get; set; } = true;
    public bool EmptyRecycleBinAfterCleaning { get; set; }
    public bool HasCompletedOnboarding { get; set; }
    /// Closing the window keeps Purge in the notification area: said once.
    public bool TrayHintShown { get; set; }
}

/// Port of CleanupHistoryEntry.
public sealed class HistoryEntry
{
    public DateTime Date { get; set; }
    public string Trigger { get; set; } = "manual"; // manual | safe | scheduled
    public long FreedBytes { get; set; }
    public int ItemCount { get; set; }
    public string? Destination { get; set; }
    public bool RecycleBinEmptied { get; set; }
    public bool RecycleBinEmptyRequested { get; set; }
    public List<string> Moved { get; set; } = [];
    public List<string> Skipped { get; set; } = [];
    public int SkippedCount { get; set; }

    [JsonIgnore]
    public string DateText => Loc.IsEn
        ? Date.ToString("MMM d, yyyy HH:mm", CultureInfo.GetCultureInfo("en-US"))
        : Date.ToString("dd/MM/yyyy HH:mm", CultureInfo.GetCultureInfo("fr-FR"));

    [JsonIgnore]
    public string FreedText => ByteFormatter.Format(FreedBytes);

    [JsonIgnore]
    public string SummaryText
    {
        get
        {
            var mode = Trigger switch
            {
                "safe" => Loc.T("Nettoyage rapide sécurisé", "Quick safe clean"),
                "scheduled" => Loc.T("Nettoyage planifié", "Scheduled clean"),
                "uninstall" => Loc.T("Désinstallation & nettoyage", "Uninstall & clean"),
                "optimization" => Loc.T("Maintenance système", "System maintenance"),
                "transfer" => Loc.T("Transfert vers un autre disque", "Move to another drive"),
                _ => Loc.T("Nettoyage manuel", "Manual clean")
            };
            var s = Loc.S(ItemCount);
            if (Trigger == "deleted-app") return Loc.T($"{ItemCount} dossier{s} résiduel{s} envoyé{s} à la Corbeille", $"{ItemCount} leftover folder{s} moved to Recycle Bin");
            if (Trigger == "optimization") return mode;
            if (Trigger == "uninstall") return Loc.T($"{ItemCount} élément{s} traité{s} · {mode}", $"{ItemCount} item{s} processed · {mode}");
            if (ItemCount == 0 && Skipped is { Count: > 0 })
                return Loc.T($"Aucun déplacement · {mode}", $"Nothing moved · {mode}");
            if (Trigger == "transfer") return Loc.T($"{ItemCount} copie{s} vérifiée{s} · {mode}", $"{ItemCount} verified cop{(ItemCount == 1 ? "y" : "ies")} · {mode}");
            if (RecycleBinEmptied) return Loc.T($"{ItemCount} élément{s} nettoyé{s} · Corbeille vidée définitivement · {mode}",
                $"{ItemCount} item{s} cleaned · Recycle Bin permanently emptied · {mode}");
            if (RecycleBinEmptyRequested) return Loc.T($"{ItemCount} élément{s} nettoyé{s} · Vidage partiel de la Corbeille · {mode}",
                $"{ItemCount} item{s} cleaned · Recycle Bin partially emptied · {mode}");
            return Loc.T(
                $"{ItemCount} élément{s} envoyé{s} à la Corbeille · {mode}",
                $"{ItemCount} item{s} moved to Recycle Bin · {mode}");
        }
    }
}

public sealed class HistoryLog
{
    public List<HistoryEntry> Entries { get; set; } = [];
    // Retain the figures for the annual recap without keeping older paths.
    public List<CleanupSummary> Archive { get; set; } = [];

    [JsonIgnore]
    public IEnumerable<CleanupSummary> Summaries =>
        Entries.Select(CleanupSummary.From).Concat(Archive ?? []);
}

public sealed record CleanupSummary(DateTime Date, string Trigger, int Count, long Bytes)
{
    internal static CleanupSummary From(HistoryEntry entry) =>
        new(entry.Date, entry.Trigger, entry.ItemCount, entry.FreedBytes);
}
