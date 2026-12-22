using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PurgeWin.Services;
using PurgeWin.Utilities;

namespace PurgeWin.Views;

public sealed partial class ScheduledPreview : UserControl
{
    public ScheduledPreview() => InitializeComponent();

    internal static async Task<bool> ShowAsync(XamlRoot root, List<ScheduledCandidate> rows, bool firstRun)
    {
        var content = new ScheduledPreview();
        content.Candidates.ItemsSource = rows;
        content.Summary.Text = rows.Count == 0
            ? Loc.T("Aucun cache éligible", "No eligible caches")
            : Loc.T($"{rows.Count} emplacement{Loc.S(rows.Count)}", $"{rows.Count} location{Loc.S(rows.Count)}") + " · " + ByteFormatter.Format(rows.Sum(r => r.Bytes));
        content.Explanation.Text = firstRun
            ? Loc.T("Seuls les éléments de cette liste encore sûrs iront à la Corbeille. Après ce premier nettoyage, les prochains nettoyages planifiés traiteront automatiquement les caches sûrs, sans vider la Corbeille.",
                    "Only listed items still marked safe will move to the Recycle Bin. After this first cleanup, scheduled runs will automatically move safe caches without emptying the Recycle Bin.")
            : Loc.T("Aperçu uniquement. Les caches sûrs seront vérifiés à nouveau à l’échéance. La Corbeille ne sera pas vidée.",
                    "Preview only. Safe caches will be checked again when the task runs. The Recycle Bin will not be emptied.");
        var dialog = new ContentDialog
        {
            XamlRoot = root, Content = content,
            Title = Loc.T("Nettoyage planifié", "Scheduled cleanup"),
            PrimaryButtonText = firstRun && rows.Count > 0 ? Loc.T("Nettoyer et autoriser", "Clean and approve") : "",
            CloseButtonText = firstRun ? Loc.T("Plus tard", "Not now") : Loc.T("Fermer", "Close"),
            DefaultButton = ContentDialogButton.Close,
        };
        return await dialog.OpenAsync() == ContentDialogResult.Primary;
    }
}
