using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PurgeWin.Services;
using PurgeWin.Theme;
using PurgeWin.Utilities;
using PurgeWin.ViewModels;
using Windows.Storage.Pickers;

namespace PurgeWin.Views;

public sealed partial class SettingsView : UserControl
{
    public static event Action? ReplayOnboardingRequested;
    private bool _loading = true;

    public SettingsView()
    {
        InitializeComponent();
        Loc.LanguageChanged += SyncTexts;
        ThemeBrushes.ThemeChanged += UpdateThemeCardBorders;
        Loaded += (_, _) => LoadSettings();
    }

    private void LoadSettings()
    {
        _loading = true;
        var settings = PurgeStore.Shared.Settings;
        var history = PurgeStore.Shared.History;
        var persisted = AppData.Load<HistoryLog>("history.json");
        if (persisted.Entries?.FirstOrDefault() is { } latest &&
            latest.Date > (history.Entries.FirstOrDefault()?.Date ?? DateTime.MinValue))
        {
            history.Entries = persisted.Entries;
            history.Archive = persisted.Archive ?? [];
        }

        CmbLang.SelectedIndex = Loc.IsEn ? 1 : 0;
        TglStartup.IsOn = SystemIntegration.IsLaunchAtStartupEnabled();
        CmbStale.SelectedIndex = settings.StaleProjectDays switch
        {
            30 => 1, 90 => 2, 180 => 3, 365 => 4, 730 => 5, _ => 0
        };
        TglAutoUpdate.IsOn = settings.AutoCheckUpdates;
        TglDeletedApps.IsOn = settings.ReviewDeletedApps;
        ChkAutoEmptyTrash.IsChecked = settings.EmptyRecycleBinAfterCleaning;
        _loading = false;

        SyncTexts();
        TxtHistoryEmpty.Visibility = history.Entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        HistoryList.Visibility = history.Entries.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateThemeCardBorders()
    {
        var mode = PurgeStore.Shared.Settings.Appearance;
        var cards = new[] { (BtnThemeAuto, AutoFrame, TxtThemeAuto), (BtnThemeLight, LightFrame, TxtThemeLight),
            (BtnThemeDark, DarkFrame, TxtThemeDark) };
        foreach (var (card, frame, label) in cards)
        {
            bool active = string.Equals(card.Tag as string, mode, StringComparison.OrdinalIgnoreCase);
            card.BorderBrush = null;
            frame.BorderBrush = active ? ThemeBrushes.Get(this, "TextPrimary") : null;
            label.Foreground = ThemeBrushes.Get(this, active ? "TextPrimary" : "TextSecondary");
            label.FontWeight = active ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
            AutomationProperties.SetName(card, Loc.T($"Thème {label.Text}", $"{label.Text} appearance"));
            AutomationProperties.SetItemStatus(card, active ? Loc.T("Sélectionné", "Selected") : "");
        }
    }

    private void RefreshExclusions()
    {
        var excluded = PurgeStore.Shared.Settings.ExcludedPaths;
        TxtNoExclusions.Visibility = excluded.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ExclusionsPanel.Visibility = excluded.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        RefreshFolderList(ExclusionsPanel, excluded, OnRemoveExclusionClick);
    }

    private void RefreshFolderList(StackPanel panel, List<string> paths, RoutedEventHandler onRemove)
    {
        if (panel is null) return;
        panel.Children.Clear();
        foreach (var path in paths.ToList())
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var tb = new TextBlock
            {
                Text = path, FontSize = 12, VerticalAlignment = VerticalAlignment.Center,
                Foreground = ThemeBrushes.Get(this, "TextSecondary"),
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var btn = new Button
            {
                Tag = path,
                Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(6, 2, 6, 2),
                Content = new FontIcon { Glyph = "\uE711", FontSize = 11 },
            };
            var action = panel == ExclusionsPanel
                ? Loc.T($"Ne plus exclure {path}", $"Stop excluding {path}")
                : Loc.T($"Retirer {path} de la liste", $"Remove {path} from the list");
            AutomationProperties.SetName(btn, action);
            ToolTipService.SetToolTip(btn, action);
            ToolTipService.SetToolTip(tb, path);
            btn.Click += onRemove;
            Grid.SetColumn(btn, 1);
            grid.Children.Add(tb);
            grid.Children.Add(btn);

            panel.Children.Add(new Border
            {
                Background = ThemeBrushes.Get(this, "FillSecondary"),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 6, 10, 6),
                Child = grid,
            });
        }
    }

    private void SyncTexts()
    {
        TxtPageTitle.Text = Loc.T("Réglages", "Settings");
        TxtPageSub.Text = Loc.T("Apparence, langue, automatisation et historique", "Appearance, language, automation, and history");
        BtnReplayOnboarding.Content = Loc.T("Visite d'accueil", "Welcome Tour");
        TxtSecAppearance.Text = Loc.T("Général", "General");
        TxtThemeAuto.Text = Loc.T("Système", "System");
        TxtThemeLight.Text = Loc.T("Clair", "Light");
        TxtThemeDark.Text = Loc.T("Sombre", "Dark");
        UpdateThemeCardBorders();
        TxtLangTitle.Text = Loc.T("Langue de l'interface", "Interface Language");
        TxtLangSub.Text = Loc.T("Basculer instantanément entre le français et l'anglais", "Switch immediately between French and English");
        LangFrItem.Content = Loc.T("Français", "French");
        LangEnItem.Content = Loc.T("Anglais", "English");

        TxtSecAutomation.Text = Loc.T("Nettoyage", "Cleaning");
        TxtSecProjects.Text = Loc.T("Outils de développement", "Developer tools");
        TxtSecReview.Text = Loc.T("Désinstallation des applications", "Uninstalling apps");
        TxtDeletedAppsTitle.Text = Loc.T("Examiner les restes après une désinstallation", "Review leftovers after uninstalling an app");
        TxtDeletedAppsSub.Text = Loc.T(
            "Quand Purge est ouvert, même dans la zone de notification, il vous propose de vérifier les fichiers restants. Rien n’est supprimé sans votre accord.",
            "While Purge is running, including in the system tray, it offers to review leftover files. Nothing is removed without your approval.");
        AutomationProperties.SetName(TglDeletedApps, TxtDeletedAppsTitle.Text);
        TxtStartupTitle.Text = Loc.T("Lancer au démarrage de Windows", "Launch at Windows Startup");
        TxtStartupSub.Text = Loc.T("Démarre Purge automatiquement à l'ouverture de session", "Starts Purge automatically when you sign in");
        TxtScheduleTitle.Text = Loc.T("Rappels de nettoyage", "Cleanup reminders");
        TxtScheduleSub.Text = Loc.T(
            "Windows programme un rappel. À la première échéance, ouvrez Purge ou revenez dans l’application pour vérifier les éléments et donner votre accord. Aux échéances suivantes, Purge envoie les caches sûrs à la Corbeille uniquement à votre retour. Il ne vide jamais la Corbeille lors de ces nettoyages.",
            "Windows schedules a reminder. The first time it’s due, open or switch to Purge to review and approve the cleanup. After that, when a cleanup is due, safe caches move to the Recycle Bin only when you open or switch to Purge. Scheduled cleanups never empty the Recycle Bin.");
        BtnPreviewSchedule.Content = Loc.T("Voir les éléments éligibles", "Preview eligible items");
        SchedOffItem.Content = Loc.T("Désactivé", "Off");
        SchedWeeklyItem.Content = Loc.T("Chaque semaine", "Weekly");
        SchedMonthlyItem.Content = Loc.T("Chaque mois", "Monthly");
        SchedQuarterlyItem.Content = Loc.T("Chaque trimestre", "Quarterly");
        SchedCustomItem.Content = Loc.T("Personnalisé…", "Custom…");
        BtnEditSchedule.Content = Loc.T("Modifier l’intervalle", "Edit interval");
        AutomationProperties.SetName(CmbSchedule, Loc.T("Fréquence des rappels", "Reminder frequency"));
        RefreshSchedule();
        RefreshComboSelection(CmbSchedule);

        TxtStaleTitle.Text = Loc.T("Considérer un projet comme inactif après", "Consider projects inactive after");
        TxtStaleSub.Text = Loc.T("L’analyse tient compte de l’activité Git et des fichiers du projet. Les gros dossiers de compilation des projets récents peuvent aussi apparaître.",
            "The scan checks project files and Git activity. Large build folders in recent projects can also appear.");
        StaleAllItem.Content = Loc.T("Tous les projets", "All projects");
        Stale30Item.Content = Loc.T("> 30 jours", "> 30 days");
        Stale90Item.Content = Loc.T("> 90 jours", "> 90 days");
        Stale180Item.Content = Loc.T("> 180 jours", "> 180 days");
        Stale365Item.Content = Loc.T("1 an", "1 year");
        Stale730Item.Content = Loc.T("2 ans", "2 years");
        RefreshComboSelection(CmbStale);
        TxtAutoUpdateTitle.Text = Loc.T("Vérifier les mises à jour au démarrage", "Check for updates on startup");
        TxtAutoUpdateSub.Text = Loc.T("Recherche discrètement si une nouvelle version est disponible sur GitHub", "Silently checks if a newer version is available on GitHub");
        ChkAutoEmptyTrash.Content = Loc.T("Vider la Corbeille après nettoyage", "Empty Recycle Bin after cleaning");
        TxtAutoEmptyHint.Text = Loc.T("Après un nettoyage manuel, supprime définitivement toute la Corbeille des disques concernés, anciens éléments compris.",
            "After manual cleaning, permanently empties the entire Recycle Bin on the affected drives, including older items.");
        TxtCustomRootsTitle.Text = Loc.T("Dossiers de projets personnalisés", "Custom Project Folders");
        TxtCustomRootsSub.Text = Loc.T("Dossiers supplémentaires inspectés par Outils de dev", "Extra folders scanned by Dev Tools");
        BtnAddProjectFolder.Content = Loc.T("+ Ajouter", "+ Add Folder");

        AutomationProperties.SetName(CmbLang, TxtLangTitle.Text);
        AutomationProperties.SetName(CmbStale, TxtStaleTitle.Text);
        AutomationProperties.SetName(TglStartup, TxtStartupTitle.Text);
        AutomationProperties.SetName(TglAutoUpdate, TxtAutoUpdateTitle.Text);
        TxtSecHistory.Text = Loc.T("Mises à jour et historique", "Updates and history");
        TxtHistoryTitle.Text = Loc.T("Historique des nettoyages", "Cleaning history");
        TxtHistoryEmpty.Text = Loc.T("Aucun nettoyage effectué pour le moment.", "No cleanups recorded yet.");
        var history = PurgeStore.Shared.History;
        BtnYearRecap.Content = Loc.T("Bilan annuel", "Annual recap");
        BtnYearRecap.Visibility = history.Summaries.Any(s => s.Count > 0 || s.Bytes > 0) ? Visibility.Visible : Visibility.Collapsed;
        long lifetime = history.Summaries.Sum(entry => entry.Bytes);
        var comparison = SizeComparisonCatalog.Describe(lifetime);
        TxtLifetimeTotal.Text = lifetime > 0
            ? $"{Loc.T("Volume nettoyé (Corbeille comprise) :", "Volume cleaned (including Recycle Bin):")} {ByteFormatter.Format(lifetime)}"
                + (comparison is { } c ? $" ({c.Label})" : "")
            : "";
        TxtLifetimeTotal.Visibility = lifetime > 0 ? Visibility.Visible : Visibility.Collapsed;
        // HistoryEntry does not raise property changes. Recreate the item
        // templates so computed summaries use the newly selected locale.
        HistoryList.ItemsSource = null;
        HistoryList.ItemsSource = history.Entries;
        TxtSecExclusions.Text = Loc.T("Dossiers exclus", "Excluded folders");
        TxtExclusionsSub.Text = Loc.T("Les dossiers que vous avez demandé à Purge d'ignorer lors des analyses.", "Folders you asked Purge to skip during scans.");
        TxtNoExclusions.Text = Loc.T("Aucun dossier exclu.", "No excluded folders.");
        RefreshFolderList(CustomRootsPanel, PurgeStore.Shared.Settings.CustomProjectRoots, OnRemoveCustomRootClick);
        RefreshExclusions();

        TxtSecReset.Text = Loc.T("Réinitialisation et désinstallation", "Reset and uninstall");
        TxtResetTitle.Text = Loc.T("Réinitialiser Purge", "Reset Purge");
        TxtSelfUninstallDesc.Text = Loc.T(
            "Retire le démarrage automatique et le rappel planifié. Les réglages et l’historique locaux vont à la Corbeille.",
            "Removes the startup entry and scheduled reminder. Local settings and history go to the Recycle Bin.");
        BtnSelfUninstall.Content = Loc.T("Réinitialiser…", "Reset…");
        TxtRemoveTitle.Text = Loc.T("Désinstaller Purge", "Uninstall Purge");
        TxtRemoveSub.Text = Loc.T("Recherchez Purge dans les applications installées de Windows.",
            "Find Purge in Windows installed apps.");
        BtnInstalledApps.Content = Loc.T("Ouvrir les paramètres", "Open settings");
    }

    private void RefreshComboSelection(ComboBox cmb)
    {
        if (cmb is null) return;
        bool prev = _loading;
        _loading = true;
        int idx = cmb.SelectedIndex;
        cmb.SelectedIndex = -1;
        cmb.SelectedIndex = idx;
        _loading = prev;
    }

    private void OnThemeCardClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string mode })
        {
            PurgeStore.Shared.SetAppearance(mode);
            UpdateThemeCardBorders();
        }
    }

    private void CmbLang_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || CmbLang is null) return;
        PurgeStore.Shared.SetLanguage(CmbLang.SelectedIndex == 1 ? "en" : "fr");
    }

    private async void OnStartupToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (SystemIntegration.SetLaunchAtStartup(TglStartup.IsOn)) return;
        _loading = true;
        TglStartup.IsOn = SystemIntegration.IsLaunchAtStartupEnabled();
        _loading = false;
        await ShowIntegrationFailureAsync(Loc.T("Impossible de modifier le démarrage automatique.",
            "Could not update Windows startup registration."));
    }

    private async void CmbSchedule_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || CmbSchedule is null || CmbSchedule.SelectedIndex < 0) return;
        var frequency = CmbSchedule.SelectedIndex switch
        {
            1 => "weekly", 2 => "monthly", 3 => "quarterly", 4 => "custom", _ => "off"
        };
        if (PurgeStore.Shared.Settings.ScheduledFrequency != frequency)
            await ChangeScheduleAsync(frequency);
    }
}
