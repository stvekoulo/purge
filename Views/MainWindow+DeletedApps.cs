using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PurgeWin.Models;
using PurgeWin.Services;
using PurgeWin.Theme;
using PurgeWin.Utilities;
using PurgeWin.ViewModels;

namespace PurgeWin.Views;

public sealed partial class MainWindow
{
    private CancellationTokenSource? _deletedAppLifetime;
    private ContentDialog? _deletedAppDialog;

    internal void ConfigureDeletedApps()
    {
        Closed -= OnDeletedAppWindowClosed;
        StopDeletedApps();
        if (!PurgeStore.Shared.Settings.ReviewDeletedApps) return;
        Closed += OnDeletedAppWindowClosed;
        _deletedAppLifetime = new CancellationTokenSource();
        _ = WatchDeletedAppsAsync(_deletedAppLifetime.Token);
    }

    private void OnDeletedAppWindowClosed(object sender, WindowEventArgs args) => StopDeletedApps();

    private void StopDeletedApps()
    {
        _deletedAppLifetime?.Cancel();
        _deletedAppLifetime?.Dispose();
        _deletedAppLifetime = null;
        _deletedAppDialog?.Hide();
        _deletedAppDialog = null;
    }

    private bool CanReviewDeletedApp(PurgeStore store) =>
        _foreground && !_scheduleBusy && !_reviewingTrayAction && !store.IsScanning && !store.IsCleaning
        && !store.ShowCelebration && OnboardingControl.Visibility != Visibility.Visible && store.Settings.ReviewDeletedApps;

    private bool CanShowDeletedApp(PurgeStore store) => CanReviewDeletedApp(store) &&
        RootGrid.XamlRoot is { } root && VisualTreeHelper.GetOpenPopupsForXamlRoot(root).Count == 0;

    private static DeletedApp[] GetWatchedApps(PurgeStore store) =>
        store.InstalledApps.Where(app => app.CanUninstall && app.Leftovers.Count > 0)
            .GroupBy(app => app.Key, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() == 1)
            .Select(group => group.First())
            .Select(app => new DeletedApp(app.Key, app.DisplayName, app.Leftovers
                .Where(item => item.IsExactMatch && Path.GetFileName(item.Path).Equals(app.DisplayName, StringComparison.OrdinalIgnoreCase)
                    && store.CanReviewLeftover(app, item))
                .Select(item => item.Path).ToArray()))
            .Where(app => app.Paths.Length > 0).ToArray();

    private async Task WatchDeletedAppsAsync(CancellationToken lifetime)
    {
        var store = PurgeStore.Shared;
        var watcher = new DeletedAppWatcher();
        var scope = store.CurrentScanContext;
        CleanOutcome? previous = store.LastCleanOutcome;
        InstalledAppItem[] baseline = [];
        DeletedApp[] watched = [];
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(20));
        try
        {
            do
            {
                if (store.IsScanning || store.IsCleaning || !store.HasActiveDrives || store.UninstallPhase != ScanPhase.Done) continue;
                // Clear candidates after an in-app uninstall. The user already
                // reviewed that batch and may have intentionally kept folders.
                if (!ReferenceEquals(scope, store.CurrentScanContext)
                    || (!ReferenceEquals(previous, store.LastCleanOutcome) && store.LastCleanTrigger == "uninstall"))
                {
                    scope = store.CurrentScanContext;
                    watcher = new DeletedAppWatcher();
                    baseline = [];
                    watched = [];
                }
                previous = store.LastCleanOutcome;
                if (scope.Token.IsCancellationRequested) continue;
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime, scope.Token);
                var token = linked.Token;
                try
                {
                    if (!baseline.SequenceEqual(store.InstalledApps))
                    {
                        baseline = store.InstalledApps.ToArray();
                        watched = GetWatchedApps(store);
                    }
                    var keys = await Task.Run(() => DeletedAppWatcher.ReadKeys(token), token);
                    token.ThrowIfCancellationRequested();
                    if (!ReferenceEquals(scope, store.CurrentScanContext) || store.IsCleaning || store.IsScanning) continue;
                    watcher.Observe(watched, keys);
                    if (watcher.Next is not { } app || !CanShowDeletedApp(store)) continue;
                    var folders = await Task.Run(() => DeletedAppWatcher.Review(app, scope.Scope, token), token);
                    token.ThrowIfCancellationRequested();
                    if (folders.Length == 0) { watcher.Dismiss(app.Key); continue; }
                    if (!CanShowDeletedApp(store) || !ReferenceEquals(scope, store.CurrentScanContext)) continue;
                    DeletedAppFolder[] approved;
                    try { approved = await ReviewDeletedAppAsync(app.Name, folders); }
                    catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
                    {
                        // A competing ContentDialog won the race. Keep this review pending.
                        continue;
                    }
                    watcher.Dismiss(app.Key);
                    if (approved.Length == 0 || token.IsCancellationRequested) continue;
                    var current = await Task.Run(() => DeletedAppWatcher.Review(app, scope.Scope, token), token);
                    token.ThrowIfCancellationRequested();
                    if (!ReferenceEquals(scope, store.CurrentScanContext) || !CanReviewDeletedApp(store)) continue;
                    if (!approved.All(folder => current.Contains(folder)))
                    {
                        if (CanShowDeletedApp(store))
                        {
                            var notice = new ContentDialog
                            {
                                XamlRoot = RootGrid.XamlRoot, CloseButtonText = "OK",
                                Title = Loc.T("Dossiers conservés", "Folders kept"),
                                Content = Loc.T("Les dossiers ou les applications installées ont changé. Aucun dossier n’a été déplacé.",
                                    "The folders or installed apps have changed. No folders were moved.")
                            };
                            await notice.ShowAsync();
                        }
                        continue;
                    }
                    await store.CleanDeletedAppAsync(app.Name, approved.Select(f => f.Path).ToArray());
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    // An incomplete registry or directory read cannot confirm removal.
                }
                catch (System.Runtime.InteropServices.COMException ex) { App.LogCrash("Deleted app dialog", ex); }
            } while (await timer.WaitForNextTickAsync(lifetime));
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) { App.LogCrash("Deleted app review", ex); }
    }

    private async Task<DeletedAppFolder[]> ReviewDeletedAppAsync(string name, DeletedAppFolder[] folders)
    {
        var panel = new StackPanel { Spacing = 12, MaxWidth = 480 };
        panel.Children.Add(new TextBlock
        {
            Text = Loc.T(
                $"Windows ne répertorie plus {name}. Ces dossiers portent le même nom et peuvent contenir vos données. Cochez uniquement ceux à déplacer dans la Corbeille.",
                $"Windows no longer lists {name}. These folders match its name and may contain personal data. Check only the folders you want to recycle."),
            TextWrapping = TextWrapping.Wrap
        });
        var dialog = new ContentDialog
        {
            XamlRoot = RootGrid.XamlRoot,
            RequestedTheme = ThemeBrushes.IsDarkTheme() ? ElementTheme.Dark : ElementTheme.Light,
            Title = Loc.T("Vérifier les dossiers restants", "Review remaining folders"),
            Content = panel, DefaultButton = ContentDialogButton.Close,
            PrimaryButtonText = Loc.T("Mettre à la Corbeille", "Move to Recycle Bin"),
            IsPrimaryButtonEnabled = false, CloseButtonText = Loc.T("Tout conserver", "Keep all")
        };
        var choices = new Dictionary<CheckBox, DeletedAppFolder>();
        foreach (var folder in folders)
        {
            var box = new CheckBox
            {
                IsChecked = false,
                Content = new TextBlock { Text = $"{folder.Path}\n{ByteFormatter.Format(folder.Bytes)}", TextWrapping = TextWrapping.Wrap }
            };
            choices.Add(box, folder);
            box.Click += (_, _) => dialog.IsPrimaryButtonEnabled = choices.Keys.Any(b => b.IsChecked == true);
            panel.Children.Add(box);
        }
        _deletedAppDialog = dialog;
        try
        {
            return await dialog.ShowAsync() == ContentDialogResult.Primary
                ? choices.Where(c => c.Key.IsChecked == true).Select(c => c.Value).ToArray() : [];
        }
        finally { if (ReferenceEquals(_deletedAppDialog, dialog)) _deletedAppDialog = null; }
    }
}
