using System.Security.Cryptography;
using System.Text.Json;
using PurgeWin.Models;
using PurgeWin.Utilities;

namespace PurgeWin.Services;

public sealed record ScheduledCandidate(string Title, string Path, long Bytes)
{
    public string SizeText => ByteFormatter.Format(Bytes);
}

internal sealed class ScheduleApproval
{
    public string Plan { get; set; } = "";
    public string ScheduleId { get; set; } = "";
    public DateOnly LastCustomAttempt { get; set; }
    public DateTime LastRun { get; set; }
    public DateTime SnoozedUntil { get; set; }
}

internal sealed class ScheduleReminder
{
    internal const string FileName = "schedule-due.json";
    public string PlanId { get; set; } = "";
    public DateTime Created { get; set; }

    internal bool IsDue(AppSettings settings, ScheduleApproval approval, DateTime now)
    {
        if (settings.ScheduledFrequency is not ("weekly" or "monthly" or "quarterly" or "custom")) return false;
        bool same = approval.ScheduleId == settings.ScheduledPlanId;
        if (same && (approval.SnoozedUntil > now || approval.LastRun.Date == now.Date)) return false;
        if (settings.ScheduledFrequency == "custom")
            return ScheduledCleanup.CustomDueDate(settings, approval) is { } date &&
                date.ToDateTime(new TimeOnly(12, 0)) <= now;
        if (PlanId == settings.ScheduledPlanId && Created != default && Created <= now && (!same || Created > approval.LastRun))
            return true;
        // Catch a missed task while the computer was asleep.
        var start = same && approval.LastRun != default ? approval.LastRun.Date :
            settings.CustomIntervalStart.ToDateTime(TimeOnly.MinValue);
        if (start == default || start > now || start.Year == 9999) return false;
        var next = settings.ScheduledFrequency switch
        {
            "weekly" => start.AddDays(1 + (7 - (int)start.DayOfWeek) % 7),
            "monthly" => new DateTime(start.Year, start.Month, 1).AddMonths(1),
            _ => new DateTime(start.Year, start.Month, 1).AddMonths(3)
        };
        return now >= next.AddHours(12);
    }
}

internal sealed record ScheduledCleanup(PathScope Scope, List<CacheItem> Caches, List<(string Title, string Path)> Developer)
{
    // Swift's custom month is 30 days, unlike the calendar-month preset.
    internal static int IntervalDays(int amount, string unit) => amount is < 1 or > 365 ? 0
        : unit switch { "day" => amount, "week" => amount * 7, "month" => amount * 30, _ => 0 };

    internal static DateOnly? CustomDueDate(AppSettings settings, ScheduleApproval approval)
    {
        if (settings.ScheduledFrequency != "custom") return null;
        int days = IntervalDays(settings.CustomIntervalAmount, settings.CustomIntervalUnit);
        var start = settings.CustomIntervalStart;
        if (days == 0 || start == default) return null;
        if (approval.ScheduleId == settings.ScheduledPlanId && approval.LastCustomAttempt > start)
            start = approval.LastCustomAttempt;
        return start.DayNumber <= DateOnly.MaxValue.DayNumber - days ? start.AddDays(days) : null;
    }

    // Keep approval separate: saving unrelated preferences in an already open
    // app must not overwrite a decision from the scheduled task. An update that
    // changes what the catalogs may delete also needs a new approval.
    internal static string Plan(AppSettings settings) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            ForegroundReview = 1, settings.ScheduledPlanId, settings.ScheduledFrequency, settings.SelectedDrive,
            settings.CustomIntervalAmount, settings.CustomIntervalUnit, settings.CustomIntervalStart,
            settings.ExcludedPaths, settings.CustomProjectRoots, settings.StaleProjectDays,
            App = typeof(ScheduledCleanup).Assembly.GetName().Version?.ToString(),
            Catalog = CacheCatalog.Entries.Select(e => JsonSerializer.Serialize(e)), Dev = DevScanner.GlobalScope,
        })));

    internal static async Task<ScheduledCleanup> ScanAsync(AppSettings settings, CancellationToken token = default)
    {
        var excluded = (settings.ExcludedPaths ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var roots = PathScope.AvailableRoots().Where(root => settings.SelectedDrive == "ALL"
            || root.Equals(settings.SelectedDrive, StringComparison.OrdinalIgnoreCase)).ToArray();
        var scope = new PathScope(roots, excluded);
        if (roots.Length == 0) return new(scope, [], []);

        var caches = await CacheScanner.ScanAsync(null, excluded, token, roots);
        var devItems = await DevScanner.ScanAsync(null, excluded, settings.StaleProjectDays,
            settings.CustomProjectRoots ?? [], roots, token, globalCachesOnly: true);
        var dev = devItems.Where(i => i.IsSafe && i.Section == DevSectionKind.GlobalCache)
            .SelectMany(i => i.Paths.Where(scope.CanDelete).Select(path => (i.Title, path))).ToList();
        var running = RunningAppDetector.FindRunning(caches.Select(i => i.Id))
            .Select(app => app.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new(scope, caches.Where(i => i.IsSafe && !running.Contains(i.Id)).ToList(), dev);
    }

    internal Task<List<ScheduledCandidate>> PreviewAsync(CancellationToken token = default) => Task.Run(() =>
    {
        var rows = new Dictionary<string, ScheduledCandidate>(StringComparer.OrdinalIgnoreCase);
        void Add(string title, FileSystemInfo target)
        {
            token.ThrowIfCancellationRequested();
            var path = target.FullName;
            if (rows.ContainsKey(path) || !Scope.CanDelete(path)) return;
            try { rows[path] = new(title, path, FolderSizing.MeasureEntry(target, token)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        foreach (var cache in Caches)
        foreach (var target in FileDeleter.Targets(cache))
        {
            token.ThrowIfCancellationRequested();
            if (DeletionSafetyPolicy.Evaluate(target.FullName, cache.Entry) == DeletionDecision.Allowed)
                Add(cache.Title, target);
        }
        foreach (var (title, path) in Developer)
        {
            if (DeletionSafetyPolicy.IsProtected(path) || DeletionSafetyPolicy.IsSystemPath(path)
                || path.Count(c => c == '\\') < 2 || PathExpander.HasReparsePointAncestor(path)
                || PathExpander.IsReparsePoint(path)) continue;
            Add(title, Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path));
        }
        return rows.Values.OrderByDescending(c => c.Bytes).ThenBy(c => c.Title).ThenBy(c => c.Path).ToList();
    }, token);

    internal async Task<CleanOutcome> ExecuteAsync(IReadOnlySet<string>? reviewed, CancellationToken token)
    {
        var caches = await FileDeleter.CleanAsync(Caches, scope: Scope, approvedPaths: reviewed, token: token);
        var developer = Developer.Where(item => reviewed == null || reviewed.Contains(item.Path));
        var dev = await FileDeleter.CleanPathsAsync(developer, scope: Scope, token: token);
        return new(caches.FreedBytes + dev.FreedBytes, caches.MovedCount + dev.MovedCount,
            caches.MovedPaths.Concat(dev.MovedPaths).ToList(), caches.Failures.Concat(dev.Failures).ToList());
    }
}
