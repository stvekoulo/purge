using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PurgeWin.Utilities;
using PurgeWin.ViewModels;

namespace PurgeWin.Views;

public sealed partial class CelebrationOverlay : UserControl
{
    public CelebrationOverlay()
    {
        InitializeComponent();
        PurgeStore.Shared.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PurgeStore.ShowCelebration))
                SafeDispatch(UpdateVisibility);
        };
        Loc.LanguageChanged += () => SafeDispatch(UpdateVisibility);
        KeyDown += (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Escape) return;
            e.Handled = true;
            PurgeStore.Shared.DismissCelebration();
        };
    }

    private void SafeDispatch(Action action)
    {
        if (DispatcherQueue is { } q)
        {
            if (q.HasThreadAccess) action();
            else q.TryEnqueue(() => action());
        }
    }

    private void UpdateVisibility()
    {
        var store = PurgeStore.Shared;
        TxtSubtitle.Text = store.LastCleanOutcome?.RecycleBinEmptied == true
            ? Loc.T("traités · Corbeille vidée définitivement", "processed · Recycle Bin permanently emptied")
            : store.LastCleanOutcome?.RecycleBinEmptyRequested == true
                ? Loc.T("traités · Vérifiez le résultat du vidage", "processed · Check the Recycle Bin result")
            : Loc.T("déplacés dans la Corbeille (espace non encore libéré)", "moved to Recycle Bin (space not yet freed)");
        BtnDone.Content = Loc.T("Terminé", "Done");
        TxtTagline.Text = SizeComparisonCatalog.TimeTagline();

        if (store.ShowCelebration && store.LastCleanOutcome is not null)
        {
            var outcome = store.LastCleanOutcome;
            if (store.LastCleanTrigger == "uninstall")
                TxtSubtitle.Text = Loc.T("Désinstallation · volume estimé, dossiers traités compris",
                    "Uninstall · estimated size including processed folders");
            else if (store.LastCleanTrigger == "optimization")
                TxtSubtitle.Text = Loc.T("Maintenance Windows", "Windows maintenance");
            var freed = outcome.FreedBytes;
            var count = outcome.MovedCount;
            bool maintenance = store.LastCleanTrigger == "optimization";
            bool nothing = count == 0 && outcome.Failures.Count > 0;
            // Maintenance often frees nothing: "0 o" would read as a failure.
            TxtFreedBytes.Text = freed == 0 && maintenance ? Loc.T("Terminé", "Done") : ByteFormatter.Format(freed);
            TxtItemCount.Text = maintenance
                ? Loc.T($"{count} tâche{Loc.S(count)} effectuée{Loc.S(count)}", $"{count} task{Loc.S(count)} completed")
                : Loc.T($"{count} élément{Loc.S(count)} nettoyé{Loc.S(count)}", $"{count} item{Loc.S(count)} cleaned");
            if (nothing) TxtSubtitle.Text = Loc.T("aucun élément déplacé", "no items moved");
            TxtItemCount.Visibility = DoneBadge.Visibility = nothing ? Visibility.Collapsed : Visibility.Visible;
            WarningBadge.Visibility = nothing ? Visibility.Visible : Visibility.Collapsed;

            if (outcome.Failures.Count > 0)
            {
                var first = outcome.Failures[0];
                var firstName = Path.GetFileName(first.Path.TrimEnd('\\'));
                if (string.IsNullOrEmpty(firstName)) firstName = first.Path;
                var skipCount = outcome.Failures.Count;
                SkippedBanner.Visibility = Visibility.Visible;
                TxtSkippedSummary.Text = Loc.T(
                    $"{skipCount} élément{Loc.S(skipCount)} non nettoyé{Loc.S(skipCount)} ({firstName} : {first.Reason})",
                    $"{skipCount} item{Loc.S(skipCount)} skipped ({firstName}: {first.Reason})");
            }
            else
            {
                SkippedBanner.Visibility = Visibility.Collapsed;
            }

            if (SizeComparisonCatalog.Describe(freed) is { } cmp)
            {
                ComparisonChip.Visibility = Visibility.Visible;
                TxtComparison.Text = cmp.Label;
            }
            else
            {
                ComparisonChip.Visibility = Visibility.Collapsed;
            }
            Visibility = Visibility.Visible;
            DispatcherQueue.TryEnqueue(() => BtnDone.Focus(FocusState.Programmatic));
        }
        else
        {
            Visibility = Visibility.Collapsed;
        }
    }

    private void BtnDone_Click(object sender, RoutedEventArgs e) =>
        PurgeStore.Shared.DismissCelebration();
}
