using Microsoft.UI.Xaml;
using PurgeWin.Services;
using PurgeWin.Utilities;
using PurgeWin.ViewModels;

namespace PurgeWin.Views;

public sealed partial class MainWindow
{
    private bool _foreground, _scheduleBusy;
    private CancellationTokenSource? _scheduledWork;
    private const string ApprovalFile = "schedule-approval.json";

    private void OnScheduleActivation(object sender, WindowActivatedEventArgs args)
    {
        _foreground = args.WindowActivationState != WindowActivationState.Deactivated;
        if (!_foreground)
        {
            _scheduledWork?.Cancel();
            return;
        }
        SyncRecap();
        _ = CheckScheduleAsync();
    }

    private async Task CheckScheduleAsync()
    {
        var store = PurgeStore.Shared;
        if (_scheduleBusy || _deletedAppDialog != null || !_foreground || !store.Settings.HasCompletedOnboarding ||
            store.Settings.ScheduledFrequency == "off" || store.IsCleaning) return;
        _scheduleBusy = true;
        using var work = new CancellationTokenSource();
        _scheduledWork = work;
        var token = work.Token;
        try
        {
            var approval = AppData.Load<ScheduleApproval>(ApprovalFile);
            var reminder = AppData.Load<ScheduleReminder>(ScheduleReminder.FileName);
            var settings = AppData.Load<AppSettings>("settings.json");
            if (!reminder.IsDue(settings, approval, DateTime.Now)) return;
            var plan = ScheduledCleanup.Plan(settings);
            bool Ready() => _deletedAppDialog == null && !_reviewingTrayAction && _foreground && !token.IsCancellationRequested && store.HasActiveDrives &&
                !store.IsCleaning && !store.IsScanning && !store.ShowCelebration &&
                OnboardingControl.Visibility != Visibility.Visible && ScheduledCleanup.Plan(store.Settings) == plan;
            await Task.Delay(350, token);
            while (store.IsScanning) await Task.Delay(300, token);
            if (!Ready()) return;
            var batch = await ScheduledCleanup.ScanAsync(settings, token);
            if (!Ready() || batch.Scope.Roots.Count == 0) return;

            HashSet<string>? reviewed = null;
            if (approval.Plan != plan)
            {
                var rows = await batch.PreviewAsync(token);
                if (!Ready()) return;
                if (rows.Count > 0)
                {
                    // Only one dialog can be open: the reminder comes back with the next activation.
                    if (Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(RootGrid.XamlRoot).Count > 0) return;
                    if (!await ScheduledPreview.ShowAsync(RootGrid.XamlRoot, rows, true))
                    {
                        approval.ScheduleId = settings.ScheduledPlanId;
                        approval.SnoozedUntil = DateTime.Now.AddHours(1);
                        AppData.Save(ApprovalFile, approval);
                        return;
                    }
                    if (!Ready()) return;
                    reviewed = rows.Select(i => i.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    batch = await ScheduledCleanup.ScanAsync(settings, token);
                }
                else reviewed = [];
            }

            if (!Ready() || ScheduledCleanup.Plan(AppData.Load<AppSettings>("settings.json")) != plan
                || !batch.Scope.Roots.SequenceEqual(store.ActiveDriveRoots, StringComparer.OrdinalIgnoreCase)) return;
            using var cancel = store.BeginCleaning(Loc.T("Nettoyage planifié…", "Scheduled cleanup…"));
            using var stop = cancel.Token.Register(work.Cancel); // the Stop button
            bool refresh = false;
            try
            {
                var outcome = await batch.ExecuteAsync(reviewed, token);
                if (outcome.MovedCount > 0 || outcome.Failures.Count > 0)
                {
                    store.RecordOutcome(outcome, "scheduled");
                    refresh = true;
                }
                if (token.IsCancellationRequested && !refresh) return;
                if (reviewed != null && outcome.MovedCount > 0) approval.Plan = plan;
                approval.LastRun = DateTime.Now;
                approval.LastCustomAttempt = DateOnly.FromDateTime(approval.LastRun);
                approval.ScheduleId = settings.ScheduledPlanId;
                approval.SnoozedUntil = default;
                AppData.Save(ApprovalFile, approval);
            }
            finally { store.EndCleaning(); }
            if (refresh)
            {
                store.InvalidateAnalysis();
                if (_foreground) await store.ScanEverythingAsync();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { App.LogCrash("Scheduled review", ex); }
        finally
        {
            _scheduledWork = null;
            _scheduleBusy = false;
        }
    }
}
