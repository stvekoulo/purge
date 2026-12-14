using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PurgeWin.Services;
using PurgeWin.Utilities;
using PurgeWin.ViewModels;

namespace PurgeWin.Views;

public sealed partial class SettingsView
{
    private static string IntervalText(int amount, string unit) => unit switch
    {
        "day" => amount == 1 ? Loc.T("Chaque jour", "Every day") : Loc.T($"Tous les {amount} jours", $"Every {amount} days"),
        "week" => amount == 1 ? Loc.T("Chaque semaine", "Every week") : Loc.T($"Toutes les {amount} semaines", $"Every {amount} weeks"),
        "month" => Loc.T($"Tous les {amount * 30} jours ({amount} mois)", $"Every {amount * 30} days ({amount} month{(amount == 1 ? "" : "s")})"),
        _ => ""
    };

    private void RefreshSchedule()
    {
        var settings = PurgeStore.Shared.Settings;
        bool previous = _loading;
        _loading = true;
        CmbSchedule.SelectedIndex = settings.ScheduledFrequency switch
        {
            "weekly" => 1, "monthly" => 2, "quarterly" => 3, "custom" => 4, _ => 0
        };
        _loading = previous;
        bool custom = settings.ScheduledFrequency == "custom";
        BtnEditSchedule.Visibility = TxtCustomSchedule.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
        if (!custom) return;
        var due = ScheduledCleanup.CustomDueDate(settings, AppData.Load<ScheduleApproval>("schedule-approval.json"));
        if (due is null)
        {
            TxtCustomSchedule.Text = Loc.T("Intervalle invalide. Modifiez l’intervalle pour reprendre.", "Invalid interval. Edit the interval to resume.");
            return;
        }
        var now = DateTime.Now;
        var nextNoon = DateOnly.FromDateTime(now.Hour < 12 ? now : now.AddDays(1));
        var date = (due.Value < nextNoon ? nextNoon : due.Value)
            .ToString("D", CultureInfo.GetCultureInfo(Loc.IsEn ? "en-US" : "fr-FR"));
        TxtCustomSchedule.Text = IntervalText(settings.CustomIntervalAmount, settings.CustomIntervalUnit)
            + Loc.T($" · Prochaine échéance le {date} à midi", $" · Next due on {date} at noon");
    }

    private async void OnEditScheduleClick(object sender, RoutedEventArgs e) => await ChangeScheduleAsync("custom");

    private async Task ChangeScheduleAsync(string frequency)
    {
        if (!CmbSchedule.IsEnabled) return;
        var settings = PurgeStore.Shared.Settings;
        CmbSchedule.IsEnabled = BtnEditSchedule.IsEnabled = false;
        try
        {
            var amount = settings.CustomIntervalAmount;
            var unit = settings.CustomIntervalUnit;
            if (frequency == "custom")
            {
                var selection = await EditIntervalAsync(amount, unit);
                if (selection is null) return;
                if (settings.ScheduledFrequency == frequency && selection.Value == (amount, unit)
                    && settings.CustomIntervalStart != default) return;
                (amount, unit) = selection.Value;
            }
            if (!await Task.Run(() => SystemIntegration.ApplyScheduledCleaning(frequency, amount, unit)))
            {
                await ShowIntegrationFailureAsync(Loc.T("Windows n'a pas pu enregistrer la tâche planifiée. Le réglage précédent a été conservé.",
                    "Windows could not register the scheduled task. The previous setting was kept."));
                return;
            }
            settings.ScheduledFrequency = frequency;
            settings.ScheduledPlanId = Guid.NewGuid().ToString("N");
            settings.CustomIntervalStart = DateOnly.FromDateTime(DateTime.Now);
            if (frequency == "custom")
            {
                settings.CustomIntervalAmount = amount;
                settings.CustomIntervalUnit = unit;
            }
            PurgeStore.Shared.SaveSettings();
        }
        finally
        {
            RefreshSchedule();
            CmbSchedule.IsEnabled = BtnEditSchedule.IsEnabled = true;
        }
    }

    private async Task<(int Amount, string Unit)?> EditIntervalAsync(int initial, string unit)
    {
        if (XamlRoot == null) return null;
        string[] units = ["day", "week", "month"];
        var amount = new TextBox
        {
            Header = Loc.T("Intervalle", "Interval"), Text = Math.Clamp(initial, 1, 365).ToString(CultureInfo.InvariantCulture),
            Width = 104, TextAlignment = TextAlignment.Center
        };
        var picker = new ComboBox
        {
            Header = Loc.T("Unité", "Unit"), Width = 162,
            ItemsSource = new[] { Loc.T("Jours", "Days"), Loc.T("Semaines", "Weeks"), Loc.T("Mois", "Months") },
            SelectedIndex = unit switch { "day" => 0, "month" => 2, _ => 1 }
        };
        var phrase = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = Loc.T("Fréquence personnalisée", "Custom cleaning schedule"),
            Content = new StackPanel
            {
                Spacing = 16, Children =
                {
                    Line(Loc.T("Choisissez une valeur de 1 à 365. Un mois correspond à 30 jours.",
                        "Choose a value from 1 to 365. One month equals 30 days.")),
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { amount, picker } },
                    phrase
                }
            },
            PrimaryButtonText = Loc.T("Enregistrer", "Save"), CloseButtonText = Loc.T("Annuler", "Cancel"),
            DefaultButton = ContentDialogButton.Primary
        };
        (int Amount, string Unit)? parsed = null;
        void Validate()
        {
            var selectedUnit = picker.SelectedIndex is >= 0 and < 3 ? units[picker.SelectedIndex] : "";
            bool valid = int.TryParse(amount.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n)
                && ScheduledCleanup.IntervalDays(n, selectedUnit) > 0;
            parsed = valid ? (n, selectedUnit) : null;
            dialog.IsPrimaryButtonEnabled = valid;
            phrase.Text = valid ? IntervalText(n, selectedUnit) : Loc.T("Entrez un entier de 1 à 365.", "Enter a whole number from 1 to 365.");
        }
        amount.TextChanged += (_, _) => Validate();
        picker.SelectionChanged += (_, _) => Validate();
        Validate();
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? parsed : null;
    }
}
