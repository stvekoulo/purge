using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;

namespace Purge.Linux;

sealed partial class Shell
{
    string? mapRoot;
    bool recap, reminding;
    int year=DateTime.Today.Year;
    string? scope;
    string BaseFolder=>Program.Capture==null?(scope??home):"/home/demo";
    static string? ParentOf(string path)=>Path.GetDirectoryName(path)?.Replace(Path.DirectorySeparatorChar,'/');
    async Task PickScope()
    {
        if(Program.Capture!=null || running!=null || busy)return;
        try
        {
            var picked=await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions{
                AllowMultiple=false,Title=T("Choisir un dossier ou un volume monté","Choose a folder or mounted volume")});
            if(picked.Count!=1 || picked[0].TryGetLocalPath() is not string path)return;
            path=Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            if(path!=home && !Scanner.ScopeAllowed(home,path))
            {
                status=T("Choisissez un dossier personnel visible ou un volume monté.","Select a visible personal folder or mounted volume.");
                Paint();return;
            }
            SetScope(path==home?null:path);
            Go(Page.Home); await StartScan();
        }
        catch(Exception ex){status=T("Dossier inaccessible : ","Folder unavailable: ")+ex.Message;Paint();}
    }

    async Task Reminder()
    {
        if(Program.Capture!=null || OwnedWindows.Count>0 || reminding || busy || running!=null || settings.ReminderDays==0 ||
            settings.NextReminder>DateTime.Now) return;
        reminding=true;
        try
        {
            var start=await Ask(T("Rappel de nettoyage","Cleanup reminder"),
                T("Analyser maintenant ? Vous pourrez vérifier les fichiers avant tout déplacement. « Plus tard » reporte le rappel à demain.",
                "Scan now? Review files before anything moves. “Later” reminds you tomorrow."),T("Analyser","Scan"),T("Plus tard","Later"));
            settings.NextReminder=DateTime.Today.AddDays(start?settings.ReminderDays:1);
            Save();
            if(start){Go(Page.Home);await StartScan();}
        }
        finally { reminding=false; }
    }

    void ShowMap()
    {
        if(scan==null)return;
        Go(Page.Home);mapRoot=BaseFolder;Paint();
    }

    Control Map()
    {
        var folders=scan!.Folders;
        string root=mapRoot!;
        var view=new Grid { RowDefinitions=new RowDefinitions("Auto,*,Auto"), RowSpacing=16 };
        var nav=Stack(7,true);
        if(root!=BaseFolder)
            nav.Children.Add(Named(Btn("‹",()=>{ mapRoot=ParentOf(root);Paint(); }),T("Dossier parent","Parent folder")));
        nav.Children.Add(Btn(T("Ouvrir","Open")+"  ↗",()=>Open(root)));
        view.Children.Add(Row(Text(root,13,Muted,true),nav));
        var children=folders.Where(x=>x.Value>0 && ParentOf(x.Key)==root)
            .OrderByDescending(x=>x.Value).ToList();
        var parts=children.Take(18).Select(x=>(Name:Path.GetFileName(x.Key),Path:x.Key,Bytes:x.Value)).ToList();
        long other=children.Skip(18).Sum(x=>x.Value);
        if(other>0)parts.Add((T("Autres dossiers","Other folders"),root,other));
        var files=folders.GetValueOrDefault(root)-children.Sum(x=>x.Value);
        if(files>0)parts.Add((T("Fichiers directs","Direct files"),root,files));
        var palette=new[]{"#22679c","#197668","#60489c","#9a5027","#83476d","#356489"};
        Control Split(int start,int length,bool horizontal)
        {
            if(length==0)return Card(Note(T("Aucun dossier mesurable","No measurable folders")));
            if(length==1)
            {
                var item=parts[start];
                var label=Stack(2);
                label.Children.Add(Text(item.Name,13,Brushes.White,true));
                label.Children.Add(Text(SizeOf(item.Bytes),12,Brushes.White));
                var tile=ButtonOf(label,()=>{
                    if(item.Path==root)Open(root);
                    else {mapRoot=item.Path;Paint();}
                });
                tile.Background=C(palette[start%palette.Length]);tile.CornerRadius=new(9);tile.Margin=new(2);
                tile.HorizontalAlignment=HorizontalAlignment.Stretch;tile.VerticalAlignment=VerticalAlignment.Stretch;
                tile.HorizontalContentAlignment=HorizontalAlignment.Left;
                tile.MinHeight=0;tile.MinWidth=0;tile.ClipToBounds=true;tile.Padding=new(9);
                Named(tile,item.Name+" · "+SizeOf(item.Bytes));ToolTip.SetTip(tile,item.Path+" · "+SizeOf(item.Bytes));
                return tile;
            }
            long total=parts.Skip(start).Take(length).Sum(x=>x.Bytes);
            int count=1;long sum=parts[start].Bytes;
            while(count<length-1 && sum<total/2)sum+=parts[start+count++].Bytes;
            var grid=new Grid();
            var next=Split(start+count,length-count,!horizontal);
            foreach(double w in new[]{(double)sum/total,(double)(total-sum)/total})
            {
                var val=new GridLength(w,GridUnitType.Star);
                if(horizontal)grid.ColumnDefinitions.Add(new ColumnDefinition(val));
                else grid.RowDefinitions.Add(new RowDefinition(val));
            }
            if(horizontal)Grid.SetColumn(next,1);else Grid.SetRow(next,1);
            grid.Children.Add(Split(start,count,!horizontal));grid.Children.Add(next);return grid;
        }
        var map=Split(0,parts.Count,true);Grid.SetRow(map,1);view.Children.Add(map);
        var footer=Note(T("Dossiers analysés · Cliquez sur une zone pour explorer son contenu.",
            "Scanned folders · Click an area to explore its contents."));
        Grid.SetRow(footer,2);view.Children.Add(footer);return view;
    }

    Control Recap()
    {
        var body=Stack(15);
        var controls=Stack(7,true);
        foreach(var y in settings.Totals.Select(x=>x.Time.Year).Append(DateTime.Today.Year).Distinct().OrderDescending().Take(8))
        {
            int current=y;
            controls.Children.Add(Btn(y.ToString(),()=>{year=current;Paint();},y==year));
        }
        var history=settings.Totals.Where(x=>x.Time.Year==year).ToList();
        var months=Enumerable.Range(1,12).Select(i=>history.Where(x=>x.Time.Month==i).Sum(x=>x.Bytes)).ToArray();
        long max=Math.Max(1,months.Max());
        int files=history.Sum(x=>x.Files);
        var content=Stack(14);
        content.Children.Add(Text("Purge   /   "+year,15,Accent,true));
        content.Children.Add(Text(SizeOf(months.Sum()),32,Ink,true));
        content.Children.Add(Text(files+T($" fichier{S(files)} envoyé{S(files)} à la corbeille",$" file{S(files)} moved to Trash"),14,Muted));
        var plot=new Grid { ColumnDefinitions=new ColumnDefinitions("*,*,*,*,*,*,*,*,*,*,*,*"),ColumnSpacing=7 };
        for(int i=0;i<12;i++)
        {
            var band=Stack(6);band.VerticalAlignment=VerticalAlignment.Bottom;
            var bar=new Border{ Height=Math.Max(2,135.0*months[i]/max),CornerRadius=new(5),
                Background=months[i]==0?Line:C(Colors[1+i%6])};
            ToolTip.SetTip(bar,SizeOf(months[i]));band.Children.Add(bar);
            band.Children.Add(Text((i+1).ToString("00"),11,Muted));
            Grid.SetColumn(band,i);plot.Children.Add(band);
        }
        content.Children.Add(plot);
        var card=Card(content,25);
        var save=Btn(T("Exporter en PNG","Export PNG"),async ()=>{
            try
            {
                var file=await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions{
                    SuggestedFileName="Purge-"+year+".png",DefaultExtension="png",FileTypeChoices=[FilePickerFileTypes.ImagePng]});
                if (file == null) return;
                double scale = Math.Clamp(RenderScaling, 1.0, 2.0);
                int w = Math.Max(1, (int)Math.Ceiling(card.Bounds.Width * scale));
                int h = Math.Max(1, (int)Math.Ceiling(card.Bounds.Height * scale));
                using var bitmap = new RenderTargetBitmap(new PixelSize(w, h), new Vector(96 * scale, 96 * scale));
                bitmap.Render(card);
                await using var output = await file.OpenWriteAsync();
                output.SetLength(0); bitmap.Save(output);
                status=T("Image enregistrée : ","Image saved: ")+file.Name; if(statusLine!=null)statusLine.Text=status;
            }
            catch(Exception ex){status=T("Export impossible : ","Export failed: ")+ex.Message;Paint();}
        },true);
        body.Children.Add(Row(controls,save));body.Children.Add(card);
        body.Children.Add(Note(T("Le bilan inclut uniquement les déplacements réussis. L’espace est libéré après vidage de la corbeille.",
            "Only successful moves are counted. Space is reclaimed after Trash is emptied.")));
        return Scroll(body);
    }
}
