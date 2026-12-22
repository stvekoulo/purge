using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;

namespace Purge.Linux;

sealed partial class Shell : Window
{
    readonly Preferences settings = Preferences.Load();
    readonly string home = DesktopPaths.Home();
    readonly string distro = DesktopPaths.Distribution();
    readonly Bitmap logo = new(AssetLoader.Open(new Uri("avares://Purge.Linux/Assets/AppIcon.png")));
    readonly HashSet<Item> selected = [];
    Inventory? scan, previous;
    CancellationTokenSource? running;
    TextBlock? statusLine;
    TextBox? searchBox;
    Page page;
    string status = "", query = "";
    bool working;
    bool busy => working || moving != null;
    int offset;
    const int PageSize = 60;
    string T(string fr, string en) => settings.French ? fr : en;
    string S(long n) => Texts.S(n, settings.French);
    string SizeOf(long n) => Texts.Size(n, settings.French);
    IBrush C(string value) => Brush.Parse(value);
    IBrush Bg => C(settings.Light ? "#fcfbfa" : "#171615");
    IBrush Panel => C(settings.Light ? "#f5f4f3" : "#201f1e");
    IBrush Line => C(settings.Light ? "#dedbd8" : "#343231");
    IBrush Ink => C(settings.Light ? "#211f1c" : "#eeebe7");
    IBrush Muted => C(settings.Light ? "#655f59" : "#aca7a1");
    IBrush Accent => C(settings.Light ? "#6637a0" : "#d69be2");
    string[] Names => [T("Vue d’ensemble", "Overview"), T("Caches d’apps", "App caches"), T("Outils de dev", "Dev tools"),
        T("Fichiers volumineux", "Large files"), T("Doublons", "Duplicates"), T("Applications", "Applications"),
        T("Optimisation", "Optimization"), T("Réglages", "Settings"), T("À propos", "About")];
    static readonly string[] Colors = ["#928680", "#3498d3", "#1976bb", "#e9a729", "#eb7729", "#df87ab", "#5ac180"];
    static readonly string[] Icons = [
        "M2 2h8v8H2z M14 2h8v8h-8z M2 14h8v8H2z M14 14h8v8h-8z",
        "M2 3h20v5H2z M4 8v13h16V8 M9 12h6",
        "M8 3H6v6l-3 3 3 3v6h2 M16 3h2v6l3 3-3 3v6h-2",
        "M2 5h8l2 3h10v12H2z M2 10h20",
        "M8 8h13v13H8z M4 16H2V2h14v2",
        "M3 7h18l-2 14H5z M8 7V3h8v4 M10 11v6 M14 11v6",
        "M2 18a10 10 0 1 1 20 0 M12 15l6-7 M4 12h2 M12 5v2",
        "M2 6h9 M15 6h7 M2 18h4 M10 18h12 M11 3h4v6h-4z M6 15h4v6H6z",
        "M12 2a10 10 0 1 1 0 20a10 10 0 1 1 0-20 M12 10v7 M12 6v1"];

    public Shell()
    {
        Title = "Purge"; Width = 1184; Height = 727; MinWidth = 840; MinHeight = 600;
        // Onest ships without digits on purpose. Named here, the desktop font draws them at the same weight.
        FontFamily = new FontFamily("avares://Purge.Linux/Assets#Onest, Adwaita Sans, Cantarell, Ubuntu Sans, Ubuntu, Noto Sans, Segoe UI, DejaVu Sans");
        Icon = new WindowIcon(logo);
        if (Application.Current?.PlatformSettings is { } platform)
            platform.ColorValuesChanged += (_, _) => { if (settings.FollowSystem) Dispatcher.UIThread.Post(Paint); };
        KeyDown += OnShortcut;
        Paint();
        Opened += async (_, _) =>
        {
            if (Program.Capture != null) await CaptureAll();
            else
            {
                if (settings.AutoCheckUpdates) _ = CheckUpdatesAsync(silent: true);
                _ = Task.Run(() => Schedule.Refresh(new DesktopPaths(home, true).Config, settings.ScheduleDays));
                await Reminder();
            }
        };
        Activated += async (_, _) => { if (IsLoaded) await Reminder(); };
        Closing += (_, e) =>
        {
            if (!busy) { running?.Cancel(); return; }
            e.Cancel = true;
            if (statusLine != null) statusLine.Text = T("Opération en cours : attendez la fin ou arrêtez-la avant de fermer.", "Work in progress: wait for it or stop it before closing.");
        };
    }

    TextBlock Text(string value, double size = 13, IBrush? color = null, bool bold = false) => new()
    {
        Text = value, FontSize = size, Foreground = color ?? Ink, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
    };
    static StackPanel Stack(double gap = 0, bool horizontal = false) => new()
        { Spacing = gap, Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical };
    static Grid Row(Control left, Control right)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(right, 1); grid.Children.Add(left); grid.Children.Add(right); return grid;
    }
    Border Card(Control child, int pad = 15) => new() { Child = child, Background = Panel, BorderBrush = Line,
        BorderThickness = new(1), CornerRadius = new(14), Padding = new(pad) };
    Button ButtonOf(Control label, Action action, bool primary = false)
    {
        var button = new Button { Content = label, Background = primary ? Ink : Line, Foreground = primary ? Bg : Ink,
            CornerRadius = new(16), Padding = new(13, 6), MinHeight = 29, BorderThickness = new(0), FontSize = 12,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        button.Click += (_, _) => action();
        return button;
    }
    Button Btn(string label, Action action, bool primary = false) =>
        ButtonOf(Text(label, 12, primary ? Bg : Ink, true), action, primary);
    /// Screen reader name and tooltip, for controls whose content is a symbol or a layout.
    static TControl Named<TControl>(TControl control, string name, bool tip = true) where TControl : Control
    {
        AutomationProperties.SetName(control, name);
        if (tip) ToolTip.SetTip(control, name);
        return control;
    }
    // Drawn, not typed: few Linux fonts have a readable sun or moon.
    Control ThemeIcon() => new Avalonia.Controls.Shapes.Path
    {
        Data = Geometry.Parse(settings.Light ? "M20,14 A8,8 0 1 1 10,4 A6.5,6.5 0 0 0 20,14 Z"
            : "M12,8 A4,4 0 1 1 11.99,8 Z M12,2 V4 M12,20 V22 M2,12 H4 M20,12 H22 M4.9,4.9 L6.3,6.3 M17.7,17.7 L19.1,19.1 M4.9,19.1 L6.3,17.7 M17.7,6.3 L19.1,4.9"),
        Stroke = Ink, StrokeThickness = 1.5, Width = 14, Height = 14, Stretch = Stretch.Uniform
    };
    IEnumerable<Item> Items(Page p) => scan?.Rows.Where(x => x.Page == p) ?? [];
    string Metric(Page p) => p is Page.Apps or Page.Startup ? Items(p).Count().ToString()
        : SizeOf(Items(p).Sum(x => x.Size));
    void Go(Page next)
    {
        if (running == null) status = "";
        page = next; cacheDetail = null; filterType = ""; largeKind = LargeKind.All;
        maintenance = false; mapRoot = null; recap = false; selected.Clear(); offset = 0; query = ""; Paint();
    }
    void Save()
    {
        if (!settings.Save()) status = T("Échec de l’enregistrement", "Failed to save settings");
        Paint();
    }
    Control Nav(Page p, bool big = false)
    {
        var i = (int)p;
        var icon = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(Icons[i]), Stroke = big ? Brushes.White : Muted,
            StrokeThickness = 1.5, Width = big ? 16 : 13, Height = big ? 16 : 13, Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var mark = new Border { Child = icon, CornerRadius = new(8), Width = big ? 30 : 14, Height = big ? 30 : 14,
            Background = big ? C(Colors[i]) : Brushes.Transparent };
        var label = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 9 };
        label.Children.Add(mark);
        Control title = Text(Names[i], 13, big || page == p ? Ink : Muted, big || page == p);
        if (big)
        {
            string[] subtitles = ["", T("Fichiers temporaires et caches d’applications", "Temporary files and app caches"),
                T("Dossiers de compilation et dépendances", "Build folders and dependencies"),
                T("Fichiers volumineux et modèles IA locaux", "Large files and local AI models"),
                T("Copies vérifiées par SHA-256", "Copies verified with SHA-256"),
                T("Lanceurs du bureau Linux", "Desktop launchers"),
                T("Applications au démarrage et maintenance", "Startup apps and maintenance")];
            var lines = Stack(1); lines.Children.Add(title); lines.Children.Add(Text(subtitles[i], 11, Muted)); title = lines;
        }
        Grid.SetColumn(title, 1); label.Children.Add(title);
        if (scan != null && p > Page.Home && p < Page.Settings)
        {
            var count = Text(Metric(p), big ? 13 : 11, big ? Ink : Muted, big);
            Grid.SetColumn(count, 2); label.Children.Add(count);
        }
        else if (p == Page.About && updateInfo?.AssetUrl != null)
        {
            var badge = new Border { Background = Accent, CornerRadius = new(8), Padding = new(5, 1), Child = Text("1", 10, Bg, true) };
            Grid.SetColumn(badge, 2); label.Children.Add(badge);
        }
        var b = Named(ButtonOf(label, () => Go(p)), Names[i], p == Page.About && updateInfo?.AssetUrl != null);
        if (p == Page.About && updateMessage != null) ToolTip.SetTip(b, updateMessage);
        b.HorizontalAlignment = HorizontalAlignment.Stretch; b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        b.Padding = big ? new(15, 12) : new(9, 6); b.CornerRadius = new(9);
        b.Background = page == p ? Line : Brushes.Transparent;
        return b;
    }

    string TrashLabel() => scan == null ? T("Corbeille", "Trash") + "   ↗"
        : scan.TrashBytes > 0 ? T("Corbeille · ", "Trash · ") + SizeOf(scan.TrashBytes) + "  ↗"
        : scan.TrashCount > 0 ? T($"Corbeille · {scan.TrashCount} élément{S(scan.TrashCount)}  ↗", $"Trash · {scan.TrashCount} item{S(scan.TrashCount)}  ↗")
        : T("Corbeille · vide  ↗", "Trash · empty  ↗");

    void Paint()
    {
        if (settings.FollowSystem)
            settings.Light = Application.Current?.PlatformSettings?.GetColorValues().ThemeVariant == PlatformThemeVariant.Light;
        RequestedThemeVariant = settings.Light ? ThemeVariant.Light : ThemeVariant.Dark;
        Background = Bg;
        Texts.UseCulture(settings.French);
        searchBox = null;
        var focus = FocusManager?.GetFocusedElement() as Control;
        var root = new Grid { Background = Bg, ColumnDefinitions = new ColumnDefinitions("245*,755*") };
        var left = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Margin = new(10, 32, 10, 14), IsEnabled = !busy };
        var nav = Stack(4);
        var brand = Stack(9, true);
        brand.Children.Add(new Image { Source = logo, Width = 27, Height = 27 });
        brand.Children.Add(Text("Purge", 15, Ink, true));
        var tools = Stack(5, true);
        tools.Children.Add(Named(ButtonOf(ThemeIcon(), () => { settings.FollowSystem = false; settings.Light = !settings.Light; Save(); }),
            settings.Light ? T("Passer au thème sombre", "Switch to dark theme") : T("Passer au thème clair", "Switch to light theme")));
        tools.Children.Add(Named(Btn(settings.French ? "FR" : "EN", () => SetLanguage(!settings.French)), T("Switch to English", "Passer en français")));
        var top = Row(brand, tools); top.Margin = new(7, 0, 3, 20); nav.Children.Add(top);
        foreach (var p in Enum.GetValues<Page>().Where(x => x < Page.Settings))
        {
            if (p is Page.Cache or Page.Large)
            {
                var section = Text(p == Page.Cache ? T("Nettoyer", "Clean") : T("Vérifier", "Review"), 11, Muted, true);
                section.Margin = new(9, 10, 0, 0); nav.Children.Add(section);
            }
            nav.Children.Add(Nav(p));
        }
        left.Children.Add(Scroll(nav));
        var bottom = Stack(4); Grid.SetRow(bottom, 1);
        if (scan != null)
        {
            var map = Btn(T("Carte du stockage", "Storage map") + "    ↗", ShowMap);
            map.HorizontalAlignment = HorizontalAlignment.Stretch;
            bottom.Children.Add(map);
        }
        var choose = Btn(scope == null ? T("Dossier personnel   ▾", "Home folder   ▾") : Path.GetFileName(scope) + "   ▾", () => _ = PickScope());
        choose.HorizontalAlignment = HorizontalAlignment.Stretch;
        ToolTip.SetTip(choose, BaseFolder);
        var reset = Named(Btn("↻", () => { if (running != null) return; SetScope(null); Go(Page.Home); _ = StartScan(); }),
            T("Analyser à nouveau le dossier personnel", "Scan the home folder again"));
        bottom.Children.Add(Row(choose, reset));
        bottom.Children.Add(Nav(Page.Settings)); bottom.Children.Add(Nav(Page.About));
        var trash = Btn(TrashLabel(), () => Open("trash:///"));
        trash.HorizontalAlignment = HorizontalAlignment.Stretch; bottom.Children.Add(trash); left.Children.Add(bottom);
        root.Children.Add(new Border { Child = left, Background = Panel, BorderBrush = Line, BorderThickness = new(0, 0, 1, 0) });
        var main = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Margin = new(28, 52, 28, 20) };
        var head = Stack(3); head.Children.Add(Text(recap ? T("Bilan annuel", "Annual recap") : mapRoot != null ? T("Carte du stockage", "Storage map") : Names[(int)page], 21, Ink, true));
        var countNow = Items(page).Count();
        var summary = scope != null ? scope : scan != null && page > Page.Home && page < Page.Settings
            ? countNow + T(" élément", " item") + S(countNow) + "  ·  " + (page < Page.Apps ? Metric(page) : distro) : distro;
        statusLine = Text(status.Length > 0 ? status : summary, 12, Muted);
        head.Children.Add(statusLine);
        var actions = Stack(8, true);
        if (moving != null) actions.Children.Add(Btn(T("Arrêter", "Stop"), () => moving?.Cancel(), true));
        else if (mapRoot != null || recap)
            actions.Children.Add(Btn(T("Retour", "Back"), () => Go(page)));
        else if (page < Page.Settings)
        {
            actions.Children.Add(Btn(running == null ? T("Tout analyser", "Scan all") : T("Annuler", "Cancel"), () =>
            {
                if (running != null) running.Cancel(); else _ = StartScan();
            }));
            if (scan != null && running == null && page == Page.Home && scope == null)
                actions.Children.Add(Btn(T("Vérifier les caches", "Review caches"), () => Go(Page.Cache), true));
        }
        var header = Row(head, actions); header.Margin = new(0, 0, 0, 24); main.Children.Add(header);
        Control body = recap ? Recap() : mapRoot != null ? Map() : page switch { Page.Settings => Settings(), Page.About => About(),
            Page.Startup => Optimizer(), _ when scan == null || page == Page.Home => Overview(), _ => Listing() };
        body.IsEnabled = !busy;
        Grid.SetRow(body, 1); main.Children.Add(body); Grid.SetColumn(main, 1); root.Children.Add(main);
        Content = root;
        RestoreFocus(focus);
    }
}
