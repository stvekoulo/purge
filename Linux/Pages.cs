using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace Purge.Linux;

sealed partial class Shell
{
    static ScrollViewer Scroll(Control content) => new() { Content=content };
    TextBlock Note(string body)
    {
        var text=Text(body,13,Muted); text.TextWrapping=TextWrapping.Wrap;
        text.TextTrimming=TextTrimming.None; return text;
    }
    Border Rule() => new() { Height=1,Background=Line };
    Control Overview()
    {
        var body=Stack(17);
        if (scan == null)
        {
            var intro=Stack(14);
            intro.Children.Add(Text(T("Dossier personnel","Home folder"),18,Ink,true));
            intro.Children.Add(Text(BaseFolder,13,Accent));
            intro.Children.Add(Note(T("Analysez vos caches, projets et fichiers personnels. Le premier passage peut prendre quelques minutes. Aucun fichier ne sera déplacé pendant l’analyse.",
                "Scan your caches, projects and personal files. The first pass may take a few minutes. Scanning never moves files.")));
            if (running != null) intro.Children.Add(new ProgressBar { IsIndeterminate=true, Height=5 });
            else intro.Children.Add(Btn(T("Lancer l’analyse","Start scan"),()=>_=StartScan(),true));
            body.Children.Add(Card(intro,24));
        }
        else if (scan.Capacity>0)
        {
            var used=scan.Capacity-scan.Free;
            var usage=Stack(10);
            usage.Children.Add(Row(Text(SizeOf(used)+T(" utilisés"," used"),25,Ink,true),
                Text(SizeOf(scan.Free)+T(" libres"," free"),13,Muted)));
            var bar=new Grid { Height=14 };
            void Add(long size,IBrush color)
            {
                if(size<=0) return;
                var part=new Border { Background=color };
                Grid.SetColumn(part,bar.ColumnDefinitions.Count);
                bar.ColumnDefinitions.Add(new ColumnDefinition(new GridLength((double)size/scan.Capacity,GridUnitType.Star)));
                bar.Children.Add(part);
            }
            foreach(var p in new[]{Page.Cache,Page.Dev,Page.Large,Page.Duplicates})
            {
                var n=Math.Min(used,Items(p).Sum(x=>x.Size)); Add(n,C(Colors[(int)p])); used-=n;
            }
            Add(used,Muted); Add(scan.Free,Line);
            usage.Children.Add(new Border{Child=bar,ClipToBounds=true,CornerRadius=new(7)});
            usage.Children.Add(Text(T("Tailles estimées sur le volume analysé","Estimated sizes on the scanned volume"),12,Muted));
            body.Children.Add(usage);
        }
        foreach(var group in new[]{new[]{Page.Cache,Page.Dev,Page.Large,Page.Duplicates},new[]{Page.Apps,Page.Startup}})
        {
            var rows=Stack();
            foreach(var p in group) { if(rows.Children.Count>0) rows.Children.Add(Rule()); rows.Children.Add(Nav(p,true)); }
            body.Children.Add(Card(rows,0));
        }
        if(scan!=null)
            body.Children.Add(Card(Row(Text(T("Explorer les dossiers","Explore folders"),14,Ink,true),
                Btn(T("Ouvrir la carte","Show map")+"  ↗",ShowMap))));
        body.Children.Add(Note(T("Les caches Snap et Flatpak et les projets sont affichés en lecture seule.",
            "Snap and Flatpak caches and project folders are shown read-only.")));
        return Scroll(body);
    }

    string? cacheDetail;
    Control Listing()
    {
        var result=new Grid { RowDefinitions=new RowDefinitions("Auto,Auto,*,Auto"),RowSpacing=10 };
        var filter=new TextBox { Watermark=T("Rechercher…","Search…"),Text=query,
            CornerRadius=new(10),Margin=new(0,0,12,0) };
        var action=Btn("",()=>_=Confirm(),true);
        var description=scope!=null && page==Page.Cache?T("Les caches sont analysés avec le dossier personnel complet.","Scan the full home folder for caches."):scope!=null && !scope.StartsWith(home+"/") && page<Page.Apps?T("Volume externe · Lecture seule","External volume · Read only"):page switch
        {
            Page.Cache=>T($"Caches de plus de {settings.Days} jours. Fermez les applications concernées.",$"Caches older than {settings.Days} days. Close the affected apps."),
            Page.Dev=>T("Dossiers de compilation et dépendances · Consultation uniquement","Build folders and dependencies · Read only"),
            Page.Duplicates=>T("Doublons à partir de 1 Mo. La copie la plus ancienne est conservée.","Duplicates from 1 MB. The oldest copy is retained."),
            Page.Apps=>T("Gérez les applications depuis la logithèque de votre distribution.","Manage installed apps in your software center."),
            Page.Startup=>T("Choisissez les applications lancées à la connexion.","Choose apps to launch when signing in."),
            _=>T($"Fichiers à partir de {settings.Limit} Mo. Les copies conservées sont protégées.",$"Files from {settings.Limit} MB. Retained copies are protected.")
        };
        var options=Stack(5,true);
        void Chip(string id,string title)
        {
            var chip=Btn(title,()=>{filterType=id;offset=0;Paint();},filterType==id);
            options.Children.Add(chip);
        }
        if(page==Page.Cache)
        {
            Chip("",T("Tout","All"));
            Chip("clean",T("Nettoyables","Cleanable"));
            Chip("locked",T("Lecture seule","Read only"));
        }
        else if(page==Page.Apps)
        {
            Chip("",T("Tout","All"));
            Chip("flatpak","Flatpak");Chip("snap","Snap");
            options.Children.Add(Btn(gridApps?T("Liste","List"):T("Grille","Grid"),()=>{gridApps=!gridApps;Paint();}));
        }
        else if(page==Page.Dev)
        {
            Chip("",T("Tous les projets","All projects"));
            Chip("stale",T("Inactifs depuis 30 j","Inactive for 30 days"));
        }
        else options.Children.Add(Text(Names[(int)page],13,Muted,true));
        var sort=Btn(byName?T("Nom  ↓","Name  ↓"):T("Plus gros  ↓","Largest  ↓"),()=>{byName=!byName; offset=0;Paint();});
        var search=Stack(7,true);filter.Width=180;filter.Margin=default;filter.MinHeight=30;filter.FontSize=12;
        search.Children.Add(filter);if(page is not (Page.Apps or Page.Startup)) search.Children.Add(sort);
        result.Children.Add(Row(options,search));
        var toolbar=Row(Note(description),action); Grid.SetRow(toolbar,1); result.Children.Add(toolbar);
        var list=Stack(); var scroll=Scroll(list);
        Grid.SetRow(scroll,2); result.Children.Add(scroll);
        var footer=new ContentControl { HorizontalContentAlignment=HorizontalAlignment.Stretch };
        Grid.SetRow(footer,3); result.Children.Add(footer);
        if(page==Page.Cache && cacheDetail!=null)
        {
            options.Children.Clear();
            options.Children.Add(Btn("‹  "+T("Tous les caches","All caches"),()=>{cacheDetail=null;query="";offset=0;Paint();}));
        }
        var items=Items(page).Where(x=>page!=Page.Cache || cacheDetail==null || x.Title==cacheDetail).Where(x=>filterType switch
        {
            "clean"=>x.Eligible,"locked"=>!x.Eligible,
            "flatpak"=>x.Path.Contains("/flatpak/"),"snap"=>x.Path.Contains("/snapd/"),
            "stale"=>x.Modified<DateTime.UtcNow.AddDays(-30),_=>true
        }).ToList();
        if(byName || page is Page.Apps or Page.Startup) items=items.OrderBy(x=>x.Title,StringComparer.CurrentCultureIgnoreCase).ToList();
        void Count()
        {
            action.IsVisible=items.Any(i=>i.Eligible) || selected.Count>0;
            action.Content=Text(T("Corbeille","Trash")+" · "+SizeOf(selected.Sum(i=>i.Size)),12,Bg,true);
            action.IsEnabled=selected.Count>0;
        }
        void Fill()
        {
            list.Children.Clear(); scroll.Offset=default;
            var filtered=items.Where(x=>x.Title.Contains(query,StringComparison.OrdinalIgnoreCase)
                || x.Path.Contains(query,StringComparison.OrdinalIgnoreCase)).ToList();
            var groups=new Dictionary<Item,List<Item>>();
            if(page==Page.Cache && cacheDetail==null)
            {
                foreach(var group in filtered.GroupBy(x=>(x.Title,x.Eligible)))
                {
                    var first=group.First();
                    var header=first with {Size=group.Sum(x=>x.Size)};
                    groups.Add(header,group.ToList());
                }
                filtered=byName?groups.Keys.OrderBy(x=>x.Title).ToList():groups.Keys.OrderByDescending(x=>x.Size).ToList();
            }
            var shown=filtered.Skip(offset).Take(PageSize).ToList();
            if(shown.Count==0) list.Children.Add(Card(Note(T("Aucun résultat","No results"))));
            var lines=Stack();
            var tiles=new WrapPanel();
            foreach(var item in shown)
            {
                if(page==Page.Apps && gridApps){tiles.Children.Add(AppTile(item));continue;}
                if(lines.Children.Count!=0) lines.Children.Add(Rule());
                var row=new Grid { ColumnDefinitions=new ColumnDefinitions("Auto,*,Auto,Auto"),ColumnSpacing=10,Margin=new(12,10) };
                var members=groups.GetValueOrDefault(item)??[item];
                if(item.Eligible)
                {
                    var box=new CheckBox { IsChecked=members.All(selected.Contains)?true:members.Any(selected.Contains)?null:false,VerticalAlignment=VerticalAlignment.Center };
                    ToolTip.SetTip(box,item.Path);
                    box.IsCheckedChanged+=(_,_)=>{ if(box.IsChecked==true) selected.UnionWith(members); else selected.ExceptWith(members); Count(); };
                    row.Children.Add(box);
                }
                var texts=Stack(2); Grid.SetColumn(texts,1);
                texts.Children.Add(Text(item.Title,13,Ink,true));
                var detail=groups.ContainsKey(item)?members.Count+T(" fichiers · "," files · ")+
                    (item.Eligible?T("À vérifier","Review"):T("Lecture seule","Read only")):item.Path;
                var path=Text(detail,12,Muted); ToolTip.SetTip(path,item.Path); texts.Children.Add(path);
                if(item.Keeper!=null)
                {
                    var kept=Text(T("Conserver · ","Keep · ")+item.Keeper,12,Accent);
                    ToolTip.SetTip(kept,item.Keeper); texts.Children.Add(kept);
                }
                row.Children.Add(texts);
                var size=Text(item.Size>0?SizeOf(item.Size):"",12,Ink,true); Grid.SetColumn(size,2); row.Children.Add(size);
                var open=page switch
                {
                    Page.Cache when groups.ContainsKey(item)=>Btn("›",()=>{cacheDetail=item.Title;offset=0;Paint();}),
                    Page.Startup=>Btn(item.Disabled?T("Activer","Enable"):T("Désactiver","Disable"),()=>_=SwitchStartup(item)),
                    Page.Apps=>Btn(T("Gérer","Manage")+" ↗",()=>_=Manage(item)),
                    _=>Btn("↗",()=>Open(Path.GetDirectoryName(item.Path)!))
                };
                if(page<Page.Apps) ToolTip.SetTip(open,groups.ContainsKey(item)?T("Examiner les fichiers","Review files"):T("Ouvrir le dossier","Open folder")); Grid.SetColumn(open,3); row.Children.Add(open);
                lines.Children.Add(row);
            }
            if(shown.Count>0) list.Children.Add(tiles.Children.Count>0?tiles:Card(lines,0));
            var controls=Stack(6,true);
            if(page==Page.Cache && shown.Any(x=>x.Eligible))
            {
                var choices=shown.Where(x=>x.Eligible).SelectMany(x=>groups.GetValueOrDefault(x)??[x]).ToList();
                bool all=choices.All(selected.Contains);
                controls.Children.Add(Btn(all?T("Désélectionner la page","Clear page"):T("Sélectionner la page","Select page"),()=>{
                    if(all) selected.ExceptWith(choices); else selected.UnionWith(choices);
                    Fill();
                }));
            }
            if(offset>0) controls.Children.Add(Btn("‹",()=>{offset-=PageSize;Fill();}));
            if(offset+PageSize<filtered.Count) controls.Children.Add(Btn("›",()=>{offset+=PageSize;Fill();}));
            footer.Content=Row(Text($"{(shown.Count>0?offset+1:0)}–{offset+shown.Count} / {filtered.Count}   ·   {selected.Count} "+
                T("sélection(s)","selected"),12,Muted),controls);
            Count();
        }
        filter.TextChanged+=(_,_)=>{if(query==filter.Text)return; query=filter.Text??""; offset=0;Fill();};
        Fill(); return result;
    }

    async Task Confirm()
    {
        var batch=selected.ToArray();
        if (batch.Length==0 || busy || Program.Capture!=null || scan==null) return;
        if (!scan.Rows.ToHashSet().IsSupersetOf(batch)) return;
        var dialog=new Window { Title=T("Confirmer","Confirm"), Background=Bg, Width=640, Height=440,
            WindowStartupLocation=WindowStartupLocation.CenterOwner, RequestedThemeVariant=RequestedThemeVariant };
        var box=new Grid { RowDefinitions=new RowDefinitions("Auto,*,Auto"), RowSpacing=18,Margin=new(22) };
        box.Children.Add(Note(T($"Déplacer {batch.Length} fichier(s) dans la corbeille ? Vérifiez tous les chemins, y compris les sélections filtrées.",
            $"Move {batch.Length} file(s) to Trash? Review all paths, including hidden selections.")));
        var preview=new ListBox { ItemsSource=batch.Select(x=>x.Path).ToList(),
            ItemTemplate=new Avalonia.Controls.Templates.FuncDataTemplate<string>((path,_)=>Note(path)) }; Grid.SetRow(preview,1); box.Children.Add(preview);
        var buttons=Row(Btn(T("Annuler","Cancel"),()=>dialog.Close(false)),
            Btn(T("Déplacer dans la corbeille","Move to Trash"),()=>dialog.Close(true),true));
        Grid.SetRow(buttons,2); box.Children.Add(buttons); dialog.Content=box;
        if(!await dialog.ShowDialog<bool>(this)) return;
        busy=true; status=T("Déplacement…","Moving…"); Paint();
        long bytes=0; int moved=0;
        try
        {
            int done=0;
            foreach(var item in batch)
            {
                if(await Task.Run(()=>Trash.Move(home,item))) { bytes+=item.Size; moved++; }
                if(++done%25==0) {status=T("Déplacement","Moving")+$" · {done}/{batch.Length}"; Paint();}
            }
            status=$"{moved}/{batch.Length} · {SizeOf(bytes)} "+T("dans la corbeille","in Trash");
            if(moved>0) settings.Totals.Add(new(DateTime.Now,moved,bytes));
            settings.History.Insert(0,$"{DateTime.Now:g}   ·   {status}");
            settings.History=settings.History.Take(50).ToList();
        }
        catch(Exception ex) { status=ex.Message; }
        finally { busy=false; scan=null; Go(Page.Home); Save(); }
    }

    Control Settings()
    {
        var body=Stack(14);
        body.Children.Add(Text(T("Général","General"),13,Muted,true));
        void Option(string title,string value,Action action) => body.Children.Add(Card(Row(Text(title,13,Ink,true),Btn(value,action))));
        var modes=new Grid { ColumnDefinitions=new ColumnDefinitions("*,*,*") };
        for(int i=0;i<3;i++)
        {
            int index=i;
            string key=new[]{"auto","light","dark"}[i];
            var choice=Stack(5);
            using var input=Avalonia.Platform.AssetLoader.Open(new Uri($"avares://Purge.Linux/Assets/appearance-{key}.png"));
            var image=new Image{Source=new Bitmap(input),Width=64,Height=43};
            bool active=settings.FollowSystem?i==0:i==(settings.Light?1:2);
            choice.Children.Add(new Border{Child=image,Padding=new(2),BorderBrush=active?Ink:Line,BorderThickness=new(2),CornerRadius=new(7)});
            var label=Text(new[]{T("Système","System"),T("Clair","Light"),T("Sombre","Dark")}[i],12,active?Ink:Muted,active);
            label.HorizontalAlignment=HorizontalAlignment.Center; choice.Children.Add(label);
            var pick=ButtonOf(choice,()=>{settings.FollowSystem=index==0;settings.Light=index==1;Save();});
            pick.Background=Brushes.Transparent;pick.HorizontalAlignment=HorizontalAlignment.Stretch;
            Grid.SetColumn(pick,i);modes.Children.Add(pick);
        }
        var general=Stack(10);general.Children.Add(modes);general.Children.Add(Rule());
        general.Children.Add(Row(Text(T("Langue de l’interface","Language"),13,Ink,true),
            Btn(settings.French?"Français":"English",()=>{settings.French=!settings.French;Save();})));
        body.Children.Add(Card(general));

        body.Children.Add(Text(T("Nettoyage","Cleanup"),13,Muted,true));
        Option(T("Rappel au retour dans Purge","Reminder on return to Purge"),settings.ReminderDays==0?T("Désactivé","Off"):settings.ReminderDays+T(" jours"," days"),()=>{
            settings.ReminderDays=settings.ReminderDays switch {0=>7,7=>30,30=>90,_=>0};
            settings.NextReminder=DateTime.Today.AddDays(settings.ReminderDays);
            Save();
        });
        void Reset() { running?.Cancel(); scan=null; selected.Clear(); status=""; Save(); }
        Option(T("Ancienneté des caches","Cache age"),settings.Days+T(" jours"," days"),()=>{
            settings.Days=settings.Days switch {7=>30,30=>90,_=>7}; Reset(); });
        Option(T("Taille minimale des fichiers","Large file threshold"),SizeOf(settings.Limit*1000000L),()=>{
            settings.Limit=settings.Limit switch {10=>100,100=>500,_=>10}; Reset(); });
        body.Children.Add(Row(Text(T("Historique","History"),15,Ink,true),Btn(T("Bilan annuel","Annual recap"),()=>{recap=true;Paint();})));
        if(settings.History.Count==0) body.Children.Add(Note(T("Aucun nettoyage enregistré.","No recorded cleanups.")));
        foreach(var line in settings.History) body.Children.Add(Text(line,13,Muted));
        return Scroll(body);
    }

    Control About()
    {
        var body=Stack(18);
        body.Children.Add(new Image {Source=logo,Width=80,Height=80,HorizontalAlignment=HorizontalAlignment.Left});
        body.Children.Add(Text("Purge Linux   ·   0.1.0 preview 2",22,Ink,true));
        body.Children.Add(Text(distro,14,Muted));
        body.Children.Add(Card(Row(Text(T("Envoyés à la corbeille","Moved to Trash"),13,Ink,true),Text(SizeOf(settings.Totals.Sum(x=>x.Bytes)),19,Accent,true))));
        body.Children.Add(Card(Note(T("Analyse locale du dossier personnel. Les fichiers sélectionnés passent par la corbeille du bureau Linux. Les caches système et les paquets installés ne sont pas modifiés.",
            "Local home-folder scan. Selected files go through desktop Trash. System caches and installed packages are left untouched."))));
        body.Children.Add(Btn("GitHub   ↗",()=>Open("https://github.com/stvekoulo/purge")));
        body.Children.Add(Text("MIT   ·   Steven Koulo   ·   Avalonia / .NET 10",12,Muted));
        return Scroll(body);
    }
}
