using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;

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
        if (!silent) { updateMessage = T("Vérification sur GitHub…", "Checking GitHub…"); Paint(); }
        try
        {
            var (info, error) = await LinuxUpdater.CheckAsync(distro);
            if (error != null)
            {
                if (!silent) updateMessage = T("Impossible de vérifier les mises à jour : ", "Could not check for updates: ") + error;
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
            Paint();
        }
    }

    async Task AddExclusionAsync()
    {
        if (Program.Capture != null || running != null || busy) return;
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            { AllowMultiple = false, Title = T("Choisir un dossier à exclure", "Choose a folder to exclude") });
        if (picked.Count != 1 || picked[0].TryGetLocalPath() is not string path) return;
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!settings.ExcludedPaths.Contains(path, StringComparer.Ordinal))
        {
            settings.ExcludedPaths.Add(path);
            running?.Cancel(); scan = null; selected.Clear();
            Save();
        }
    }

    Control Settings()
    {
        var body = Stack(14);
        body.Children.Add(Text(T("Général", "General"), 13, Muted, true));
        void Option(string title, string value, Action action) => body.Children.Add(Card(Row(Text(title, 13, Ink, true), Btn(value, action))));
        var modes = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*") };
        for (int i = 0; i < 3; i++)
        {
            int index = i;
            string key = new[] { "auto", "light", "dark" }[i];
            var choice = Stack(5);
            using var input = Avalonia.Platform.AssetLoader.Open(new Uri($"avares://Purge.Linux/Assets/appearance-{key}.png"));
            var image = new Image { Source = new Bitmap(input), Width = 64, Height = 43 };
            bool active = settings.FollowSystem ? i == 0 : i == (settings.Light ? 1 : 2);
            choice.Children.Add(new Border { Child = image, Padding = new(2), BorderBrush = active ? Ink : Line, BorderThickness = new(2), CornerRadius = new(7) });
            var label = Text(new[] { T("Système", "System"), T("Clair", "Light"), T("Sombre", "Dark") }[i], 12, active ? Ink : Muted, active);
            label.HorizontalAlignment = HorizontalAlignment.Center; choice.Children.Add(label);
            var pick = ButtonOf(choice, () => { settings.FollowSystem = index == 0; settings.Light = index == 1; Save(); });
            pick.Background = Brushes.Transparent; pick.HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetColumn(pick, i); modes.Children.Add(pick);
        }
        var general = Stack(10); general.Children.Add(modes); general.Children.Add(Rule());
        general.Children.Add(Row(Text(T("Langue de l’interface", "Language"), 13, Ink, true),
            Btn(settings.French ? "Français" : "English", () => { settings.French = !settings.French; Save(); })));
        general.Children.Add(Rule());
        general.Children.Add(Row(Text(T("Vérifier les mises à jour au démarrage", "Check for updates on startup"), 13, Ink, true),
            Btn(settings.AutoCheckUpdates ? T("Activé", "On") : T("Désactivé", "Off"), () => { settings.AutoCheckUpdates = !settings.AutoCheckUpdates; Save(); })));
        body.Children.Add(Card(general));

        body.Children.Add(Text(T("Nettoyage", "Cleanup"), 13, Muted, true));
        Option(T("Rappel au retour dans Purge", "Reminder on return to Purge"), settings.ReminderDays == 0 ? T("Désactivé", "Off") : settings.ReminderDays + T(" jours", " days"), () =>
        {
            settings.ReminderDays = settings.ReminderDays switch { 0 => 7, 7 => 30, 30 => 90, _ => 0 };
            settings.NextReminder = DateTime.Today.AddDays(settings.ReminderDays);
            Save();
        });
        Option(T("Nettoyage planifié des caches sûrs", "Scheduled cleanup of safe caches"),
            settings.ScheduleDays switch { 7 => T("Hebdomadaire", "Weekly"), 30 => T("Mensuel", "Monthly"), _ => T("Désactivé", "Off") }, () =>
        {
            int next = settings.ScheduleDays switch { 0 => 7, 7 => 30, _ => 0 };
            if (Schedule.Apply(new DesktopPaths(home, true).Config, next)) settings.ScheduleDays = next;
            else status = T("Minuteur systemd indisponible", "systemd timer unavailable");
            Save();
        });
        void Reset() { running?.Cancel(); scan = null; selected.Clear(); status = ""; Save(); }
        Option(T("Ancienneté des caches", "Cache age"), settings.Days + T(" jours", " days"), () =>
        {
            settings.Days = settings.Days switch { 7 => 30, 30 => 90, _ => 7 }; Reset();
        });
        Option(T("Taille minimale des fichiers", "Large file threshold"), SizeOf(settings.Limit * 1000000L), () =>
        {
            settings.Limit = settings.Limit switch { 10 => 100, 100 => 500, _ => 10 }; Reset();
        });

        body.Children.Add(Row(Text(T("Dossiers exclus", "Excluded folders"), 13, Muted, true),
            Btn(T("+ Ajouter", "+ Add folder"), () => _ = AddExclusionAsync())));
        var exclBox = Stack(8);
        if (settings.ExcludedPaths.Count == 0)
            exclBox.Children.Add(Note(T("Aucun dossier exclu. Les dossiers ajoutés ici sont ignorés par l’analyse et protégés de la corbeille.",
                "No excluded folders. Folders added here are skipped during scans and protected from Trash.")));
        foreach (var path in settings.ExcludedPaths.ToList())
        {
            string p = path;
            exclBox.Children.Add(Row(Text(p, 12, Muted), Btn("×", () => { settings.ExcludedPaths.Remove(p); Reset(); })));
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
        }
        body.Children.Add(Card(upd));

        body.Children.Add(Card(Note(T("Analyse locale du dossier personnel. Les fichiers sélectionnés passent par la corbeille du bureau Linux (GIO). Les caches système et les paquets installés ne sont pas modifiés.",
            "Local home-folder scan. Selected files go through desktop Trash (GIO). System caches and installed packages are left untouched."))));
        body.Children.Add(Btn("GitHub   ↗", () => Open("https://github.com/stvekoulo/purge")));
        body.Children.Add(Text("MIT   ·   Steven Koulo   ·   Avalonia / .NET 10", 12, Muted));
        return Scroll(body);
    }
}
