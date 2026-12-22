using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Purge.Linux;

sealed partial class Shell
{
    // The scroll bar sits in the page margin, not over the cards.
    static ScrollViewer Scroll(Control content) => new() { Content = content, Margin = new(0, 0, -10, 0), Padding = new(0, 0, 10, 0) };
    TextBlock Note(string body)
    {
        var text = Text(body, 13, Muted); text.TextWrapping = TextWrapping.Wrap;
        text.TextTrimming = TextTrimming.None; return text;
    }
    Border Rule() => new() { Height = 1, Background = Line };

    Control Overview()
    {
        var body = Stack(17);
        if (scan == null)
        {
            var intro = Stack(14);
            intro.Children.Add(Text(scope == null ? T("Dossier personnel", "Home folder") : Path.GetFileName(scope), 18, Ink, true));
            intro.Children.Add(Text(BaseFolder, 13, Accent));
            intro.Children.Add(Note(T("Analysez vos caches, projets, modèles IA et fichiers personnels. Le premier passage peut prendre quelques minutes. Aucun fichier ne sera déplacé pendant l’analyse.",
                "Scan your caches, projects, AI models and personal files. The first pass may take a few minutes. Scanning never moves files.")));
            intro.Children.Add(Note(T("✓  Tout passe par la corbeille du bureau : restaurable depuis Optimisation › Corbeille.",
                "✓  Everything goes to desktop Trash: restore it from Optimization › Trash.")));
            intro.Children.Add(Note(T("✓  Clés SSH, trousseaux, coffres de mots de passe et projets Git en cours ne sont jamais touchés.",
                "✓  SSH keys, keyrings, password vaults and busy Git projects are never touched.")));
            if (running != null) intro.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 5 });
            else intro.Children.Add(Btn(T("Lancer l’analyse", "Start scan"), () => _ = StartScan(), true));
            body.Children.Add(Card(intro, 24));
        }
        else if (scan.Capacity > 0)
        {
            var used = scan.Capacity - scan.Free;
            var usage = Stack(10);
            usage.Children.Add(Row(Text(SizeOf(used) + T(" utilisés", " used"), 25, Ink, true),
                Text(SizeOf(scan.Free) + T(" libres", " free"), 13, Muted)));
            var bar = new Grid { Height = 14 };
            void Add(long size, IBrush color)
            {
                if (size <= 0) return;
                var part = new Border { Background = color };
                Grid.SetColumn(part, bar.ColumnDefinitions.Count);
                bar.ColumnDefinitions.Add(new ColumnDefinition(new GridLength((double)size / scan.Capacity, GridUnitType.Star)));
                bar.Children.Add(part);
            }
            foreach (var p in new[] { Page.Cache, Page.Dev, Page.Large, Page.Duplicates })
            {
                var n = Math.Min(used, Items(p).Sum(x => x.Size)); Add(n, C(Colors[(int)p])); used -= n;
            }
            Add(used, Muted); Add(scan.Free, Line);
            usage.Children.Add(new Border { Child = bar, ClipToBounds = true, CornerRadius = new(7) });
            usage.Children.Add(Text(T("Tailles estimées sur le volume analysé · Ctrl+R pour actualiser", "Estimated sizes on the scanned volume · Ctrl+R to refresh"), 12, Muted));
            body.Children.Add(usage);
        }
        foreach (var group in new[] { new[] { Page.Cache, Page.Dev, Page.Large, Page.Duplicates }, new[] { Page.Apps, Page.Startup } })
        {
            var rows = Stack();
            foreach (var p in group) { if (rows.Children.Count > 0) rows.Children.Add(Rule()); rows.Children.Add(Nav(p, true)); }
            body.Children.Add(Card(rows, 0));
        }
        if (scan != null)
            body.Children.Add(Card(Row(Text(T("Explorer les dossiers", "Explore folders"), 14, Ink, true),
                Btn(T("Ouvrir la carte", "Show map") + "  ↗", ShowMap))));
        body.Children.Add(Note(T("Les caches Snap et Flatpak et les volumes externes restent en lecture seule. Les projets verrouillés sont protégés.",
            "Snap and Flatpak caches and external mounts stay read-only. Locked projects are protected.")));
        return Scroll(body);
    }

    string? cacheDetail;
    Control Listing()
    {
        var result = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), RowSpacing = 10 };
        var filter = new TextBox
        {
            Watermark = T("Rechercher… (Ctrl+F)", "Search… (Ctrl+F)"), Text = query,
            CornerRadius = new(10), Width = 190, MinHeight = 30, FontSize = 12
        };
        searchBox = Named(filter, T("Rechercher", "Search"), false);
        var action = Btn("", () => _ = Confirm(), true);
        var moveBtn = Btn(T("Déplacer…", "Move…"), () => _ = MoveSelectedAsync());
        var description = scope != null && page == Page.Cache
            ? T("Les caches sont analysés avec le dossier personnel complet.", "Scan the full home folder for caches.")
            : scope != null && !Trash.IsUnder(scope, home) && page < Page.Apps
            ? T("Volume externe · Lecture seule", "External volume · Read only")
            : page switch
            {
                Page.Cache => T($"Caches de plus de {settings.Days} jours. Fermez les applications concernées.", $"Caches older than {settings.Days} days. Close the affected apps."),
                Page.Dev => T("Artefacts de build vérifiés par marqueur de projet. Les projets verrouillés restent protégés.", "Build folders verified by project markers. Locked projects stay protected."),
                Page.Duplicates => T("Doublons vérifiés par SHA-256 (≥ 1 Mo). Vous pouvez changer la copie conservée.", "SHA-256 verified duplicates (≥ 1 MB). You can switch the retained copy."),
                Page.Apps => T("Gérez les applications depuis la logithèque de votre distribution.", "Manage installed apps in your software center."),
                Page.Startup => T("Choisissez les applications lancées à la connexion.", "Choose apps to launch when signing in."),
                _ => T($"Fichiers à partir de {settings.Limit} Mo et modèles IA locaux. Les copies conservées sont protégées.", $"Files from {settings.Limit} MB and local AI models. Retained copies are protected.")
            };
        var options = Stack(5, true);
        void Chip(string id, string title) => options.Children.Add(Btn(title, () => { filterType = id; offset = 0; Paint(); }, filterType == id));
        if (page == Page.Cache)
        {
            Chip("", T("Tout", "All")); Chip("safe", T("Sûr à nettoyer", "Safe to clean"));
            Chip("review", T("À vérifier", "Review")); Chip("locked", T("Lecture seule", "Read only"));
        }
        else if (page == Page.Apps)
        {
            Chip("", T("Tout", "All")); Chip("flatpak", "Flatpak"); Chip("snap", "Snap");
            options.Children.Add(Btn(gridApps ? T("Liste", "List") : T("Grille", "Grid"), () => { gridApps = !gridApps; Paint(); }));
        }
        else if (page == Page.Dev)
        {
            Chip("", T("Tous", "All")); Chip("clean", T("Nettoyables", "Cleanable"));
            Chip("stale", T("> 30 jours", "> 30 days")); Chip("locked", T("Verrouillés", "Locked"));
        }
        else if (page == Page.Large)
        {
            var present = Items(Page.Large).Select(x => x.Kind).Distinct().Order().ToArray();
            options.Children.Add(Btn(LinuxCatalog.KindLabel(LargeKind.All, settings.French), () => { largeKind = LargeKind.All; offset = 0; Paint(); }, largeKind == LargeKind.All));
            foreach (var k in present)
            {
                var kind = k;
                int count = Items(Page.Large).Count(x => x.Kind == kind);
                options.Children.Add(Btn($"{LinuxCatalog.KindLabel(kind, settings.French)}  {count}", () => { largeKind = kind; offset = 0; Paint(); }, largeKind == kind));
            }
        }

        var sort = Btn(byName ? T("Nom  ↓", "Name  ↓") : T("Plus gros  ↓", "Largest  ↓"), () => { byName = !byName; offset = 0; Paint(); });
        var search = Stack(7, true);
        search.Children.Add(filter); if (page is not (Page.Apps or Page.Startup)) search.Children.Add(sort);
        // Pages without filters show their description on the first line.
        bool plain = page is Page.Duplicates or Page.Startup;
        result.Children.Add(Row(plain ? Note(description) : new ScrollViewer { Content = options, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled }, search));

        var rightBar = Stack(7, true);
        if (page == Page.Large) rightBar.Children.Add(moveBtn);
        rightBar.Children.Add(action);
        var toolbar = Row(plain ? new Panel() : Note(description), rightBar); toolbar.IsVisible = page != Page.Startup; Grid.SetRow(toolbar, 1); result.Children.Add(toolbar);
        var list = Stack(); var scroll = Scroll(list);
        Grid.SetRow(scroll, 2); result.Children.Add(scroll);
        var footer = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        Grid.SetRow(footer, 3); result.Children.Add(footer);
        if (page == Page.Cache && cacheDetail != null)
        {
            options.Children.Clear();
            options.Children.Add(Btn("‹  " + T("Tous les caches", "All caches"), () => { cacheDetail = null; query = ""; offset = 0; Paint(); }));
        }
        var items = Items(page).Where(x => page != Page.Cache || cacheDetail == null || x.Title == cacheDetail)
            .Where(x => page != Page.Large || largeKind == LargeKind.All || x.Kind == largeKind)
            .Where(x => filterType switch
            {
                "safe" => x.Eligible && x.Safe, "review" => x.Eligible && !x.Safe,
                "clean" => x.Eligible, "locked" => !x.Eligible,
                "flatpak" => x.Path.Contains("/flatpak/"), "snap" => x.Path.Contains("/snapd/"),
                "stale" => x.Modified < DateTime.UtcNow.AddDays(-30), _ => true
            }).ToList();
        if (byName || page is Page.Apps or Page.Startup) items = items.OrderBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase).ToList();

        List<Item> filtered = [], shown = [];
        Button? pick = null;
        var groups = new Dictionary<Item, List<Item>>();
        // Selection, totals and page controls. The rows themselves stay as they are.
        void Count()
        {
            bool hasSelection = selected.Count > 0;
            action.IsVisible = items.Any(i => i.Eligible) || hasSelection;
            action.Background = hasSelection ? Ink : Line;
            action.Content = Text(T("Mettre à la corbeille", "Move to Trash") + (hasSelection ? " · " + SizeOf(selected.Sum(i => i.Size)) : ""), 12, hasSelection ? Bg : Muted, true);
            action.IsEnabled = hasSelection;
            moveBtn.IsVisible = page == Page.Large && selected.Any(i => i.Eligible && !i.IsDir && i.Ollama == null);
            moveBtn.IsEnabled = moveBtn.IsVisible;
            var controls = Stack(6, true);
            if (page is Page.Cache or Page.Duplicates or Page.Dev && shown.Any(x => x.Eligible))
            {
                var choices = shown.Where(x => x.Eligible).SelectMany(x => groups.GetValueOrDefault(x) ?? [x]).ToList();
                bool all = choices.All(selected.Contains);
                controls.Children.Add(pick = Btn(all ? T("Désélectionner la page", "Clear page")
                    : page == Page.Duplicates ? T("Sélectionner les doublons", "Select duplicates") : T("Sélectionner la page", "Select page"), () =>
                {
                    if (all) selected.ExceptWith(choices); else selected.UnionWith(choices);
                    Fill(); pick?.Focus();
                }));
            }
            Button Step(string symbol, int step, string name)
            {
                Button? button = null;
                return button = Named(Btn(symbol, () => { offset += step; Fill(); RestoreFocus(button); }), name);
            }
            if (offset > 0) controls.Children.Add(Step("‹", -PageSize, T("Page précédente", "Previous page")));
            if (offset + PageSize < filtered.Count) controls.Children.Add(Step("›", PageSize, T("Page suivante", "Next page")));
            footer.Content = Row(Text((shown.Count == 0 ? "" : $"{offset + 1}–{offset + shown.Count} / {filtered.Count}") + (selected.Count == 0 ? "" :
                $"   ·   {selected.Count} " + T($"sélectionné{S(selected.Count)}", "selected")), 12, Muted), controls);
        }
        void Fill()
        {
            list.Children.Clear(); scroll.Offset = default;
            filtered = items.Where(x => x.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || x.Path.Contains(query, StringComparison.OrdinalIgnoreCase)
                || (x.Detail != null && x.Detail.Contains(query, StringComparison.OrdinalIgnoreCase))).ToList();
            groups.Clear();
            if (page == Page.Cache && cacheDetail == null)
            {
                foreach (var group in filtered.GroupBy(x => (x.Title, x.Eligible)))
                {
                    var first = group.First();
                    groups.Add(first with { Size = group.Sum(x => x.Size) }, group.ToList());
                }
                filtered = byName ? groups.Keys.OrderBy(x => x.Title).ToList() : groups.Keys.OrderByDescending(x => x.Size).ToList();
            }
            if (offset >= filtered.Count) offset = 0;
            shown = filtered.Skip(offset).Take(PageSize).ToList();
            if (shown.Count == 0) list.Children.Add(Card(Note(items.Count > 0 || filterType.Length > 0 || largeKind != LargeKind.All
                ? T("Aucun élément ne correspond à la recherche ou au filtre.", "Nothing matches the search or the filter.")
                : page is Page.Apps or Page.Startup ? T("Aucune application trouvée.", "No application found.") : T("Rien à signaler ici.", "Nothing to report here."))));
            var lines = Stack();
            var tiles = new WrapPanel();
            foreach (var item in shown)
            {
                if (page == Page.Apps && gridApps) { tiles.Children.Add(AppTile(item)); continue; }
                if (lines.Children.Count != 0) lines.Children.Add(Rule());
                lines.Children.Add(BuildListRow(item, groups, Count));
            }
            if (shown.Count > 0) list.Children.Add(tiles.Children.Count > 0 ? tiles : Card(lines, 0));
            Count();
        }
        filter.TextChanged += (_, _) => { if (query == filter.Text) return; query = filter.Text ?? ""; offset = 0; Fill(); };
        Fill(); return result;
    }
}
