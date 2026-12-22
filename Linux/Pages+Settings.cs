using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Purge.Linux;

sealed partial class Shell
{
    LinuxReleaseInfo? updateInfo;
    string? updateMessage;
    bool checkingUpdates;

    async Task CheckUpdatesAsync(bool silent = false)
    {
        if (checkingUpdates || Program.Capture != null) return;
        checkingUpdates = true;
        if (!silent) { updateInfo = null; updateMessage = T("Vérification sur GitHub…", "Checking GitHub…"); Paint(); }
        try
        {
            var (info, error) = await LinuxUpdater.CheckAsync(distro);
            if (error != null)
            {
                if (!silent) updateMessage = T("Vérification impossible. Contrôlez votre connexion puis réessayez. Détail : ", "Could not check for updates. Check your connection and try again. Details: ") + error;
            }
            else if (info?.AssetUrl != null)
            {
                updateInfo = info;
                updateMessage = T($"Nouvelle version disponible : {info.Version} ({info.AssetName})",
                    $"Update available: {info.Version} ({info.AssetName})");
            }
            else
            {
                updateInfo = info;
                if (!silent) updateMessage = T("Purge Linux est à jour.", "Purge Linux is up to date.");
            }
        }
        finally
        {
            checkingUpdates = false;
            if (!silent || updateInfo?.AssetUrl != null) Paint();
        }
    }

    async Task AddExclusionAsync()
    {
        if (Program.Capture != null || busy) return;
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            { AllowMultiple = false, Title = T("Choisir un dossier à exclure", "Choose a folder to exclude") });
        if (picked.Count != 1 || picked[0].TryGetLocalPath() is not string path) return;
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!settings.ExcludedPaths.Contains(path, StringComparer.Ordinal))
        {
            settings.ExcludedPaths.Add(path);
            DropResults();
        }
    }

    /// The results no longer match the settings: the next scan starts clean.
    void DropResults()
    {
        bool had = scan != null || running != null;
        scan = previous = null; running?.Cancel(); selected.Clear();
        status = had ? T("Réglage modifié : relancez l’analyse.", "Setting changed: scan again.") : "";
        Save();
    }

    ComboBox Choice<TValue>(string name, (TValue Value, string Label)[] values, TValue current, Action<TValue> set)
    {
        var box = Named(new ComboBox { ItemsSource = values.Select(v => v.Label).ToList(), MinWidth = 150, FontSize = 12, CornerRadius = new(10),
            SelectedIndex = Array.FindIndex(values, v => Equals(v.Value, current)) }, name, false);
        // The page is rebuilt after a change: let the list close first.
        box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) Dispatcher.UIThread.Post(() => set(values[box.SelectedIndex].Value)); };
        return box;
    }

    ToggleSwitch Toggle(string name, bool value, Action<bool> set)
    {
        var toggle = Named(new ToggleSwitch { IsChecked = value, OnContent = T("Activé", "On"), OffContent = T("Désactivé", "Off"), FontSize = 12 }, name, false);
        toggle.IsCheckedChanged += (_, _) => set(toggle.IsChecked == true);
        return toggle;
    }

    async Task SetScheduleAsync(int days)
    {
        if (await Task.Run(() => Schedule.Apply(new DesktopPaths(home, true).Config, days))) { settings.ScheduleDays = days; status = ""; }
        else status = T("Minuteur systemd indisponible : nettoyage planifié non modifié.", "systemd timer unavailable: schedule unchanged.");
        Save();
    }

    Control Settings()
    {
        var body = Stack(14);
        body.Children.Add(Text(T("Général", "General"), 13, Muted, true));
        Control Line(string title, Control value) => Row(Text(title, 13, Ink, true), value);
        var modes = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*") };
        for (int i = 0; i < 3; i++)
        {
            int index = i;
            string key = new[] { "auto", "light", "dark" }[i];
            var choice = Stack(5);
            using var input = Avalonia.Platform.AssetLoader.Open(new Uri($"avares://Purge.Linux/Assets/appearance-{key}.png"));
            var image = new Image { Source = new Bitmap(input), Width = 64, Height = 43 };
            bool active = settings.FollowSystem ? i == 0 : i == (settings.Light ? 1 : 2);
            choice.Children.Add(new Border { Child = image, Padding = new(2), BorderBrush = active ? Ink : this.Line, BorderThickness = new(2), CornerRadius = new(7) });
            var label = Text(new[] { T("Système", "System"), T("Clair", "Light"), T("Sombre", "Dark") }[i], 12, active ? Ink : Muted, active);
            label.HorizontalAlignment = HorizontalAlignment.Center; choice.Children.Add(label);
            var pick = ButtonOf(choice, () => { settings.FollowSystem = index == 0; settings.Light = index == 1; Save(); });
            Named(pick, label.Text!, false);
            pick.Background = Brushes.Transparent; pick.HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetColumn(pick, i); modes.Children.Add(pick);
        }
        var general = Stack(10); general.Children.Add(modes); general.Children.Add(Rule());
        string language = T("Langue de l’interface", "Language"), updates = T("Vérifier les mises à jour au démarrage", "Check for updates on startup");
        general.Children.Add(Line(language, Choice(language, [(true, "Français"), (false, "English")], settings.French, SetLanguage)));
        general.Children.Add(Rule());
        general.Children.Add(Line(updates, Toggle(updates, settings.AutoCheckUpdates, on => { settings.AutoCheckUpdates = on; Save(); })));
        body.Children.Add(Card(general));

        body.Children.Add(Text(T("Nettoyage", "Cleanup"), 13, Muted, true));
        string off = T("Désactivé", "Off"), days = T(" jours", " days");
        string reminder = T("Rappel au retour dans Purge", "Reminder on return to Purge"), schedule = T("Nettoyage planifié des caches sûrs", "Scheduled cleanup of safe caches"),
            age = T("Ancienneté des caches", "Cache age"), size = T("Taille minimale des fichiers", "Large file threshold");
        var cleaning = Stack(10);
        cleaning.Children.Add(Line(reminder, Choice(reminder, [(0, off), (7, "7" + days), (30, "30" + days), (90, "90" + days)], settings.ReminderDays, value =>
        {
            settings.ReminderDays = value;
            settings.NextReminder = DateTime.Today.AddDays(value);
            Save();
        })));
        cleaning.Children.Add(Rule());
        cleaning.Children.Add(Line(schedule, Choice(schedule, [(0, off), (7, T("Hebdomadaire", "Weekly")), (30, T("Mensuel", "Monthly"))],
            settings.ScheduleDays, value => _ = SetScheduleAsync(value))));
        cleaning.Children.Add(Rule());
        cleaning.Children.Add(Line(age, Choice(age, [(7, "7" + days), (30, "30" + days), (90, "90" + days)], settings.Days, value => { settings.Days = value; DropResults(); })));
        cleaning.Children.Add(Rule());
        cleaning.Children.Add(Line(size, Choice(size, new[] { 10, 100, 500 }.Select(n => (n, SizeOf(n * 1000000L))).ToArray(), settings.Limit, value => { settings.Limit = value; DropResults(); })));
        body.Children.Add(Card(cleaning));

        body.Children.Add(Row(Text(T("Dossiers exclus", "Excluded folders"), 13, Muted, true),
            Btn(T("+ Ajouter", "+ Add folder"), () => _ = AddExclusionAsync())));
        var exclBox = Stack(8);
        if (settings.ExcludedPaths.Count == 0)
            exclBox.Children.Add(Note(T("Aucun dossier exclu. Les dossiers ajoutés ici sont ignorés par l’analyse et protégés de la corbeille.",
                "No excluded folders. Folders added here are skipped during scans and protected from Trash.")));
        foreach (var path in settings.ExcludedPaths.ToList())
        {
            string p = path;
            exclBox.Children.Add(Row(Text(p, 12, Muted), Named(Btn("×", () => { settings.ExcludedPaths.Remove(p); DropResults(); }), T("Retirer ", "Remove ") + p)));
        }
        body.Children.Add(Card(exclBox));

        body.Children.Add(Row(Text(T("Historique", "History"), 15, Ink, true), Btn(T("Bilan annuel", "Annual recap"), () => { recap = true; Paint(); })));
        if (settings.History.Count == 0) body.Children.Add(Note(T("Aucun nettoyage enregistré.", "No recorded cleanups.")));
        foreach (var line in settings.History) body.Children.Add(Text(line, 13, Muted));
        return Scroll(body);
    }

    Control About()
    {
        var body = Stack(18);
        body.Children.Add(new Image { Source = logo, Width = 80, Height = 80, HorizontalAlignment = HorizontalAlignment.Left });
        body.Children.Add(Text($"Purge Linux   ·   {LinuxUpdater.CurrentVersion}", 22, Ink, true));
        body.Children.Add(Text($"{distro}  ·  {LinuxUpdater.CurrentArch()} ({LinuxUpdater.PreferredPackageExt(distro)})", 14, Muted));
        body.Children.Add(Card(Row(Text(T("Envoyés à la corbeille", "Moved to Trash"), 13, Ink, true), Text(SizeOf(settings.Totals.Sum(x => x.Bytes)), 19, Accent, true))));

        var upd = Stack(10);
        upd.Children.Add(Row(Text(T("Mises à jour GitHub", "GitHub updates"), 14, Ink, true),
            Btn(checkingUpdates ? T("Vérification…", "Checking…") : T("Vérifier les mises à jour", "Check for updates"),
                () => _ = CheckUpdatesAsync(silent: false))));
        if (!string.IsNullOrEmpty(updateMessage)) upd.Children.Add(Note(updateMessage));
        if (updateInfo?.AssetUrl != null)
        {
            var links = Stack(8, true);
            links.Children.Add(Btn(T("Télécharger le paquet  ↗", "Download package  ↗"), () => Open(updateInfo.AssetUrl), true));
            links.Children.Add(Btn(T("Notes de version  ↗", "Release notes  ↗"), () => Open(updateInfo.ReleaseUrl)));
            upd.Children.Add(links);
            if (updateInfo.Sha256 is { } sum) upd.Children.Add(Note(T("Empreinte SHA-256 à comparer après le téléchargement : ", "SHA-256 to compare after downloading: ") + sum));
        }
        body.Children.Add(Card(upd));

        body.Children.Add(Card(Note(T("Analyse locale du dossier personnel. Les fichiers sélectionnés passent par la corbeille du bureau Linux (GIO). Les outils de maintenance système ne s’exécutent qu’à votre demande.",
            "Local home-folder scan. Selected files go through desktop Trash (GIO). System maintenance tools only run when you ask."))));
        body.Children.Add(Btn("GitHub   ↗", () => Open("https://github.com/stvekoulo/purge")));
        body.Children.Add(Text("MIT   ·   Steven Koulo   ·   Avalonia / .NET 10", 12, Muted));
        return Scroll(body);
    }
}
