using Avalonia;
using Avalonia.Media.Imaging;
using PurgeWin.Services;

namespace Purge.Linux;

static class Checks
{
    public static int Run()
    {
        var root=Directory.CreateTempSubdirectory("purge-linux-").FullName;
        try
        {
            void Check(bool ok,string message)
            {
                if (!ok) throw new Exception(message);
                Console.WriteLine("PASS "+message);
            }
            string FileAt(string name, string content)
            {
                string path=Path.Combine(root,name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path,content);
                return path;
            }
            string a=FileAt("Téléchargements/A","hello");
            string b=FileAt("Téléchargements/B","hello");
            FileAt("Téléchargements/C","world");
            FileAt("Projet/package.json","{}");
            FileAt("Projet/node_modules/mod/a.js","module");
            FileAt(".config/autostart/test.desktop","[Desktop Entry]\nName=Test");
            FileAt(".local/share/applications/test.desktop","[Desktop Entry]\nName=Local");
            foreach(var path in new[]{".cache/thumbnails/a",".var/app/test/cache/a","snap/firefox/common/.cache/a"})
                File.SetLastWriteTimeUtc(FileAt(path,"old data"),DateTime.UtcNow.AddDays(-12));
            FileAt(".cache/thumbnails/recent","new");
            FileAt(".ssh/key","never");
            if(OperatingSystem.IsLinux()) File.CreateSymbolicLink(Path.Combine(root,"linked"),a);
            Inventory Scan(CancellationToken t=default)=>new Scanner(root,1,7,false).Run(t);
            var rows=Scan().Rows;
            var start=rows.Single(x=>x.Page==Page.Startup);
            var config=Path.Combine(root,".config");
            Autostart.Change(config,start);
            var paused=Scan().Rows.Single(x=>x.Page==Page.Startup);
            Check(paused.Disabled,"user autostart disabled");
            Autostart.Change(config,paused);
            Check(!Scan().Rows.Single(x=>x.Page==Page.Startup).Disabled,"user autostart enabled");
            var system=FileAt(".test/etc/autostart/global.desktop","[Desktop Entry]\nName=Global\nExec=test");
            var global=new Item(Page.Startup,"Global",system,0,File.GetLastWriteTimeUtc(system));
            var local=Autostart.Change(config,global);
            Check(File.Exists(local)&&!Autostart.Disabled(File.ReadLines(system)),"system launcher left intact");
            Autostart.Change(config,global with{Path=local,Modified=File.GetLastWriteTimeUtc(local),Disabled=true});
            Check(!File.Exists(local) && File.Exists(system),"override restored");
            Check(Scan().Folders[Path.Combine(root,"Projet")]==8,"folder map totals");
            Check(!Scanner.ScopeAllowed(root,Path.Combine(root,".ssh")),"hidden scope refused");
            var partial=new Scanner(root,1,7,false,Path.Combine(root,"Téléchargements")).Run(default);
            Check(partial.Rows.All(x=>x.Page is not (Page.Cache or Page.Dev)),"focused scan");
            var copy=rows.Single(x=>x.Page==Page.Duplicates);
            Check(Trash.Valid(root,copy),"identical pair");
            Check(rows.Any(x=>x.Path==copy.Keeper&&!x.Eligible),"keeper protected");
            Check(rows.Count(x=>x.Page==Page.Cache)==3 && rows.Count(x=>x.Page==Page.Cache&&x.Eligible)==1,"age, Snap and Flatpak");
            Check(rows.Single(x=>x.Page==Page.Dev).Size==6,"project size");
            Check(rows.Count(x=>x.Page is Page.Apps or Page.Startup)==2,"desktop entries");
            Check(!rows.Any(x=>x.Title is "key" or "linked"),"private paths and symlinks");
            Check(!Trash.Valid(root+"-other",copy),"scope");
            File.WriteAllText(copy.Keeper!,"other");
            Check(!Trash.Valid(root,copy),"changed keeper");
            Check(!Scan().Rows.Any(x=>x.Page==Page.Duplicates),"same size distinct contents");
            try { Scan(new CancellationToken(true)); throw new Exception("cancellation"); }
            catch(OperationCanceledException) { Check(true,"cancellation"); }
            if(OperatingSystem.IsLinux() && Environment.GetEnvironmentVariable("PURGE_TEST_TRASH")=="1")
            {
                var target=FileAt("trash-"+Guid.NewGuid()+".txt","temporary data");
                var candidate=Scan().Rows.Single(x=>x.Path==target);
                Check(Trash.Move(root,candidate).GetAwaiter().GetResult() && !File.Exists(target),"GIO move synthetic file");
            }
            return 0;
        }
        finally { Directory.Delete(root,true); }
    }
}

sealed partial class Shell
{
    async Task CaptureAll()
    {
        string dir=Program.Capture!;
        Directory.CreateDirectory(dir);
        List<Item> items=[];
        void Add(Page p,string label,string path,long size,string? keeper=null) =>
            items.Add(new(p,label,"/home/demo/"+path,size,DateTime.UtcNow,Keeper:keeper,Eligible:p is Page.Large or Page.Cache or Page.Duplicates));
        Add(Page.Cache,"Chromium"," .cache/chromium/Default/Cache/Cache_Data/example".Trim(),84300000);
        Add(Page.Cache,"pip"," .cache/pip/http-v2/10/example".Trim(),15200000);
        Add(Page.Dev,"studio  /  node_modules","Code/studio/node_modules",3100000000);
        Add(Page.Dev,"atlas  /  target","Code/atlas/target",840000000);
        Add(Page.Large,"Ubuntu.iso","Téléchargements/Ubuntu.iso",5600000000);
        Add(Page.Duplicates,"Archive.zip","Téléchargements/Archive.zip",540000000,"/home/demo/Documents/Archive.zip");
        Add(Page.Apps,"Firefox"," .local/share/applications/firefox.desktop".Trim(),0);
        Add(Page.Startup,"Nextcloud",".config/autostart/nextcloud.desktop",0);
        Add(Page.Apps,"Studio",".local/share/applications/studio.desktop",0);
        Add(Page.Apps,"Files",".local/share/applications/org.gnome.Nautilus.desktop",0);
        Add(Page.Apps,"Maps",".local/share/flatpak/exports/share/applications/org.gnome.Maps.desktop",0);
        for(int m=1;m<=DateTime.Today.Month;m++)
            settings.Totals.Add(new(new DateTime(year,m,1),m*3,125000000L*(1+m*7%11)));
        scan=new(items,256000000000,54000000000,0) {Folders=new(){
            ["/home/demo/Code"]=3940000000,["/home/demo/Code/studio"]=3100000000,
            ["/home/demo/Code/atlas"]=840000000,["/home/demo/Téléchargements"]=6140000000,
            ["/home/demo/.cache"]=99500000,["/home/demo/Documents"]=540000000}};
        async Task Take(string name)
        {
            await Task.Delay(350);
            using var image=new RenderTargetBitmap(new PixelSize((int)Bounds.Width,(int)Bounds.Height));
            image.Render((Avalonia.Visual)Content!);
            image.Save(Path.Combine(dir,name+".png"));
        }
        foreach(var p in Enum.GetValues<Page>().Append(Page.Home))
        {
            Go(p);await Take(p+(settings.Light?"Light":""));
            if(p==Page.Home && !settings.Light){ShowMap();await Take("Map");}
            if(p==Page.Cache){cacheDetail="Chromium";Paint();await Take("CacheDetail");}
            if(p==Page.Startup){maintenance=true;Paint();await Take("Maintenance");}
            if(p==Page.Settings){recap=true;Paint();await Take("Recap");}
            if(p==Page.Apps){gridApps=false;Paint();await Take("AppsList");}
            if(p==Page.About) {settings.Light=true;settings.French=false;}
        }
        Close();
    }
}
