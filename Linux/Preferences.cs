using System.Text.Json;

namespace Purge.Linux;

record Cleanup(DateTime Time, int Files, long Bytes);

sealed class Preferences
{
    public bool FollowSystem { get; set; }
    public bool Light { get; set; }
    public bool French { get; set; } = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fr";
    public int ReminderDays { get; set; }
    public DateTime NextReminder { get; set; }
    public List<Cleanup> Totals { get; set; } = [];
    public int Days { get; set; } = 7;
    public int Limit { get; set; } = 100;
    public List<string> History { get; set; } = [];
    public List<string> ExcludedPaths { get; set; } = [];
    public bool AutoCheckUpdates { get; set; }
    public int ScheduleDays { get; set; }

    string file = "";
    DateTime stamp;

    public static Preferences Load() => Program.Capture != null ? new() { French = true }
        : Read(Path.Combine(new DesktopPaths(DesktopPaths.Home(), true).Config, "purge-linux", "settings.json"));

    /// One invalid value falls back to its default and the rest is kept.
    /// An unreadable file is copied aside before anything can overwrite it.
    public static Preferences Read(string file)
    {
        var p = new Preferences();
        try
        {
            if (File.Exists(file)) p = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(file)) ?? p;
            p.stamp = File.GetLastWriteTimeUtc(file);
        }
        catch (JsonException)
        {
            try { File.Copy(file, file + ".bad", true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        p.file = file;
        if (p.Days is not (7 or 30 or 90)) p.Days = 7;
        if (p.Limit is not (10 or 100 or 500)) p.Limit = 100;
        if (p.ReminderDays is not (0 or 7 or 30 or 90)) p.ReminderDays = 0;
        if (p.ScheduleDays is not (0 or 7 or 30)) p.ScheduleDays = 0;
        p.Totals = (p.Totals ?? []).Where(x => x != null).ToList();
        p.History = (p.History ?? []).Where(x => x != null).ToList();
        p.ExcludedPaths = (p.ExcludedPaths ?? []).Where(Path.IsPathFullyQualified)
            .Select(x => Path.TrimEndingDirectorySeparator(Path.GetFullPath(x)))
            .Distinct(StringComparer.Ordinal).ToList();
        return p;
    }

    public void Record(int files, long bytes, string line)
    {
        Totals.Add(new(DateTime.Now, files, bytes));
        History = History.Prepend($"{DateTime.Now:g}   ·   {line}").Take(50).ToList();
    }

    public bool Save()
    {
        if (Program.Capture != null) return true;
        string tmp = file + "." + Guid.NewGuid();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            // The scheduled run may have saved while this window was open: keep its entries.
            if (File.Exists(file) && File.GetLastWriteTimeUtc(file) != stamp && Read(file) is var other)
            {
                Totals = Totals.Union(other.Totals).OrderBy(x => x.Time).ToList();
                History = History.Except(other.History).Concat(other.History).Take(50).ToList();
            }
            File.WriteAllText(tmp, JsonSerializer.Serialize(this));
            File.Move(tmp, file, true);
            stamp = File.GetLastWriteTimeUtc(file);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        finally { try { File.Delete(tmp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    }
}
