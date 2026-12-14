using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using System.Diagnostics;
using PurgeWin.Services;

namespace Purge.Linux;

static class Autostart
{
    // System launchers are shadowed in the user's config. Never write to /etc.
    public static bool Disabled(IEnumerable<string> lines) =>
        lines.SkipWhile(x=>x!="[Desktop Entry]").Skip(1).TakeWhile(x=>!x.StartsWith('['))
             .Any(x=>x is "Hidden=true" or "X-GNOME-Autostart-enabled=false");

    public static string Change(string config, Item item)
    {
        var dir=Path.GetFullPath(Path.Combine(config,"autostart"));
        var path=Path.Combine(dir,Path.GetFileName(item.Path));
        if(item.Page!=Page.Startup || Path.GetExtension(path)!=".desktop" ||
            PathExpander.HasReparsePointAncestor(item.Path) || PathExpander.IsReparsePoint(item.Path) ||
            File.GetLastWriteTimeUtc(item.Path)!=item.Modified ||
            !UnixFile.TryRead(item.Path,out _) || !File.Exists(item.Path)) throw new IOException(item.Path);
        bool own=path==item.Path;
        if(!own && (File.Exists(path) || new FileInfo(path).LinkTarget!=null)) throw new IOException(path);
        if(PathExpander.HasReparsePointAncestor(dir)) throw new IOException(dir);
        Directory.CreateDirectory(dir);
        if(!ScanFiles.CanWalkRoot(dir)) throw new IOException(dir);
        var lines=File.ReadAllLines(item.Path).ToList();
        var start=lines.IndexOf("[Desktop Entry]");
        if(start<0 || Disabled(lines)!=item.Disabled) throw new IOException(item.Path);
        const string tag="X-Purge-Override=true";
        if (own && item.Disabled && lines.Contains(tag))
        {
            // Only remove our own exact, non-executable override.
            if (!lines.SequenceEqual(new[]{"[Desktop Entry]","Type=Application","Name="+item.Title,"Hidden=true",tag}))
                throw new IOException(path);
            File.Delete(path);
            return path;
        }
        if(!own)
        {
            if(item.Disabled) throw new IOException(item.Path);
            lines=["[Desktop Entry]","Type=Application","Name="+item.Title,"Hidden=true",tag];
        }
        else
        {
            for(int i=start+1;i<lines.Count && !lines[i].StartsWith('[');)
                if(lines[i].StartsWith("Hidden=") || lines[i].StartsWith("X-GNOME-Autostart-enabled="))
                    lines.RemoveAt(i);
                else i++;
            lines.Insert(start+1,item.Disabled?"Hidden=false":"Hidden=true");
        }
        var tmp=Path.Combine(dir,".purge-"+Guid.NewGuid());
        try
        {
            File.WriteAllLines(tmp,lines);
            if(OperatingSystem.IsLinux()) File.SetUnixFileMode(tmp,UnixFileMode.UserRead|UnixFileMode.UserWrite);
            if(own && File.GetLastWriteTimeUtc(path)!=item.Modified) throw new IOException(path);
            File.Move(tmp,path,own);
        }
        finally { if(File.Exists(tmp)) File.Delete(tmp); }
        return path;
    }
}

sealed partial class Shell
{
    bool maintenance, gridApps=true, byName;
    string filterType="";
    async Task<bool> Ask(string title,string detail,string confirm)
    {
        var dialog=new Window { Title=title,Background=Bg,Width=490,SizeToContent=SizeToContent.Height,
            WindowStartupLocation=WindowStartupLocation.CenterOwner, RequestedThemeVariant=RequestedThemeVariant };
        var content=Stack(18); content.Margin=new(24);
        content.Children.Add(Text(title,18,Ink,true));
        content.Children.Add(Note(detail));
        content.Children.Add(Row(Btn(T("Annuler","Cancel"),()=>dialog.Close(false)),
            Btn(confirm,()=>dialog.Close(true),true)));
        dialog.Content=content;
        return await dialog.ShowDialog<bool>(this);
    }
    async Task SwitchStartup(Item item)
    {
        if(Program.Capture!=null || !OperatingSystem.IsLinux())return;
        var label=item.Disabled?T("Activer","Enable"):T("Désactiver","Disable");
        if(!await Ask(label+" · "+item.Title,T("Changer le démarrage à la prochaine connexion ?\n","Change startup at next sign-in?\n")+item.Path,label)) return;
        try
        {
            Autostart.Change(new DesktopPaths(home,true).Config,item);
            await StartScan();
        }
        catch(Exception e) { status=e.Message; Paint(); }
    }

    async Task Manage(Item item)
    {
        if(Program.Capture!=null || !OperatingSystem.IsLinux())return;
        string id=Path.GetFileNameWithoutExtension(item.Path);
        if(!await Ask(T("Gérer l’application","Manage application"),item.Title+"\n"+
            T("Vérifiez l’application dans la logithèque et confirmez la désinstallation sur sa fiche.",
              "Check the app in the software center and confirm removal on its details page."),T("Ouvrir","Open")))return;
        if(File.Exists("/usr/bin/gnome-software"))
            await RunTool("gnome-software","--details="+id+".desktop");
        else if(File.Exists("/usr/bin/plasma-discover"))
            await RunTool("plasma-discover","--application", "appstream://"+Uri.EscapeDataString(id));
        else await RunTool("gio","open","appstream://"+Uri.EscapeDataString(id));
    }
    async Task RunTool(string tool,params string[] args)
    {
        if(Program.Capture!=null || !OperatingSystem.IsLinux())return;
        try
        {
            var info=new ProcessStartInfo("/usr/bin/"+tool) {UseShellExecute=false};
            foreach(var arg in args)info.ArgumentList.Add(arg);
            using var job=Process.Start(info) ?? throw new IOException(tool);
            if(tool is "gnome-disks" or "gnome-software" or "plasma-discover")return;
            await job.WaitForExitAsync();
            status=job.ExitCode==0?T("Opération terminée","Operation complete"):T("Opération impossible","Operation failed");
        }
        catch(Exception e) {status=e.Message;}
        Paint();
    }

    Control Optimizer()
    {
        var result=new Grid {RowDefinitions=new RowDefinitions("Auto,*"),RowSpacing=14};
        var tabs=Stack(5,true);
        tabs.Children.Add(Btn(T("Applications au démarrage","Startup apps")+"  "+Items(Page.Startup).Count(),()=>{maintenance=false;Paint();},!maintenance));
        tabs.Children.Add(Btn(T("Maintenance système","System maintenance"),()=>{maintenance=true;Paint();},maintenance));
        result.Children.Add(tabs);
        var tools=Stack(12);
        void Tool(string name,string desc,string? file,Action action)
        {
            var info=Stack(4);info.Children.Add(Text(name,14,Ink,true));info.Children.Add(Note(desc));
            bool installed=file==null || File.Exists("/usr/bin/"+file) || Program.Capture!=null;
            var run=Btn(installed?T("Exécuter","Run"):T("Indisponible","Unavailable"),action);
            run.IsEnabled=installed;
            tools.Children.Add(Card(Row(info,run)));
        }
        Tool(T("Cache des polices","Font cache"),T("Actualiser l’index des polices accessibles.","Refresh the font index."),"fc-cache",()=>_=RunTool("fc-cache","-f"));
        Tool(T("Base des applications","Application database"),T("Mettre à jour les associations MIME personnelles.","Refresh user MIME associations."),
            "update-desktop-database",()=>_=RunTool("update-desktop-database",Path.Combine(new DesktopPaths(home,true).Data,"applications")));
        Tool(T("Utilitaire de disques","Disk utility"),T("Examiner les volumes dans Disques de GNOME.","Inspect volumes in GNOME Disks."),"gnome-disks",()=>_=RunTool("gnome-disks"));
        Tool(T("Corbeille","Trash"),T("Examiner les fichiers et restaurer une sélection.","Review files and restore a selection."),null,()=>Open("trash:///"));
        var content=maintenance?Scroll(tools):Listing();
        Grid.SetRow(content,1); result.Children.Add(content); return result;
    }

    Control AppTile(Item item)
    {
        var panel=Stack(11);
        panel.HorizontalAlignment=HorizontalAlignment.Center;
        var icon=Text(item.Title.Length>0?System.Globalization.StringInfo.GetNextTextElement(item.Title):"·",24,Accent,true);
        icon.HorizontalAlignment=HorizontalAlignment.Center;
        panel.Children.Add(new Border {CornerRadius=new(13),Background=Line,Width=54,Height=54,Child=icon,HorizontalAlignment=HorizontalAlignment.Center});
        var title=Text(item.Title,13,Ink,true); title.MaxWidth=134; title.HorizontalAlignment=HorizontalAlignment.Center;
        panel.Children.Add(title);
        var manage=Btn(T("Gérer","Manage")+"  ↗",()=>_=Manage(item));
        manage.HorizontalAlignment=HorizontalAlignment.Center;
        panel.Children.Add(manage);
        var card=Card(panel,13);card.Width=156;card.Margin=new(0,0,11,11);
        ToolTip.SetTip(card,item.Path);
        return card;
    }
}
