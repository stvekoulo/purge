using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PurgeWin.Utilities;
using PurgeWin.ViewModels;

namespace PurgeWin.Views;

/// Purge for Windows: Welcome -> First Scan -> Results with
/// SizeComparisonCatalog anchor and choice between Clean Safe Now or Review First.
public sealed partial class OnboardingOverlay : UserControl
{
    private PurgeStore Store => PurgeStore.Shared;

    public OnboardingOverlay()
    {
        InitializeComponent();
        Loc.LanguageChanged += () => SafeDispatch(SyncTexts);
        Store.PropertyChanged += (_, e) =>
        {
            if (Visibility == Visibility.Visible && e.PropertyName is nameof(PurgeStore.TotalReclaimableBytes)
                or nameof(PurgeStore.SafeBytes) or nameof(PurgeStore.SafeCount) or nameof(PurgeStore.IsScanning) or nameof(PurgeStore.IsCleaning))
            {
                SafeDispatch(SyncResults);
            }
        };
        Loaded += (_, _) => SafeDispatch(SyncTexts);
    }

    private void SafeDispatch(Action action)
    {
        if (DispatcherQueue is { } q)
        {
            if (q.HasThreadAccess) action();
            else q.TryEnqueue(() => action());
        }
    }

    public void ShowWelcome()
    {
        StepWelcome.Visibility = Visibility.Visible;
        StepResults.Visibility = Visibility.Collapsed;
        Visibility = Visibility.Visible;
        SyncTexts();
    }

    private void SyncTexts()
    {
        TxtWelcomeTitle.Text = Loc.T("Bienvenue dans Purge", "Welcome to Purge");
        TxtWelcomeSub.Text = Loc.T(
            "Libérez de l'espace sur vos disques en toute sécurité.",
            "Declutter your drives safely and transparently.");
        TxtPillar1Title.Text = Loc.T("✓ Corbeille Windows par défaut", "✓ Recycle Bin by default");
        TxtPillar1Sub.Text = Loc.T(
            "Vérifiez la sélection et le réglage du vidage automatique avant de confirmer le nettoyage.",
            "Review your selection and the automatic emptying setting before confirming cleanup.");
        TxtPillar2Title.Text = Loc.T("✓ Analyse locale de vos disques", "✓ Strict Allowlist & Multi-Drive Scan");
        TxtPillar2Sub.Text = Loc.T(
            "Choisissez un disque ou analysez-les tous. Vous pouvez exclure des dossiers dans les réglages.",
            "Choose one drive or scan them all. You can exclude folders in Settings.");
        BtnStartScan.Content = Loc.T("Voir les résultats de l'analyse →", "See Scan Results →");

        BtnReviewFirst.Content = Loc.T("Tout examiner d'abord", "Review everything first");
        SyncResults();
    }

    private void SyncResults()
    {
        if (Visibility != Visibility.Visible) return;
        TxtResultsKicker.Text = Store.IsScanning ? Loc.T("ANALYSE EN COURS", "SCANNING")
            : Loc.T("VOLUME ESTIMÉ DES ÉLÉMENTS REPÉRÉS", "ESTIMATED SIZE OF ITEMS FOUND");
        BtnCleanSafeNow.IsEnabled = !Store.IsCleaning && !Store.IsScanning;
        long total = Store.CacheBytes + Store.DevBytes + Store.LargeFileBytes + Store.LeftoverBytes;
        long safe = Store.SafeBytes;
        TxtResultsBytes.Text = ByteFormatter.Format(total > 0 ? total : safe);

        var cmp = SizeComparisonCatalog.Describe(total > 0 ? total : safe);
        if (cmp is { } c)
        {
            ComparisonChip.Visibility = Visibility.Visible;
            TxtComparison.Text = c.Label;
        }
        else
        {
            ComparisonChip.Visibility = Visibility.Collapsed;
        }

        TxtSafeLine.Text = Loc.T(
            $"{ByteFormatter.Format(safe)} sûrs à nettoyer immédiatement ({Store.SafeCount} éléments)",
            $"{ByteFormatter.Format(safe)} safe to clean right now ({Store.SafeCount} items)");
        TxtReviewLine.Text = Loc.T(
            "Les catégories peuvent se recouper. Vérifiez les fichiers volumineux et les projets avant de les supprimer.",
            "Categories may overlap. Review large files and projects before removing them.");

        BtnCleanSafeNow.Content = Store.IsScanning ? Loc.T("Analyse en cours…", "Scanning…")
            : safe > 0
                ? Loc.T($"Vérifier et nettoyer ({ByteFormatter.Format(safe)})", $"Review and clean ({ByteFormatter.Format(safe)})")
                : Loc.T("Continuer", "Continue");
    }

    private void OnStartScanClick(object sender, RoutedEventArgs e)
    {
        StepWelcome.Visibility = Visibility.Collapsed;
        StepResults.Visibility = Visibility.Visible;
        SyncResults();
    }

    private async void OnCleanSafeNowClick(object sender, RoutedEventArgs e)
    {
        bool clean = Store.SafeBytes > 0;
        if (clean && !await DeletionConfirmDialog.ConfirmSafeAsync(XamlRoot)) return;
        CompleteOnboarding();
        if (clean)
            await Store.CleanSafeItemsAsync();
    }

    private void OnReviewFirstClick(object sender, RoutedEventArgs e)
    {
        CompleteOnboarding();
        Store.SelectedTab = AppTab.Overview;
    }

    private void CompleteOnboarding()
    {
        Store.Settings.HasCompletedOnboarding = true;
        Store.SaveSettings();
        Visibility = Visibility.Collapsed;
    }
}
