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
        lines.SkipWhile(x => x != "[Desktop Entry]").Skip(1).TakeWhile(x => !x.StartsWith('['))
             .Any(x => x is "Hidden=true" or "X-GNOME-Autostart-enabled=false");

    public static string Change(string config, Item item)
    {
        var dir = Path.GetFullPath(Path.Combine(config, "autostart"));
        var path = Path.Combine(dir, Path.GetFileName(item.Path));
        if (item.Page != Page.Startup || Path.GetExtension(path) != ".desktop" ||
            PathExpander.HasReparsePointAncestor(item.Path) || PathExpander.IsReparsePoint(item.Path) ||
            File.GetLastWriteTimeUtc(item.Path) != item.Modified ||
            !UnixFile.TryRead(item.Path, out _) || !File.Exists(item.Path)) throw new IOException(item.Path);
        bool own = path == item.Path;
        if (!own && (File.Exists(path) || new FileInfo(path).LinkTarget != null)) throw new IOException(path);
        if (PathExpander.HasReparsePointAncestor(dir)) throw new IOException(dir);
        Directory.CreateDirectory(dir);
        if (!ScanFiles.CanWalkRoot(dir)) throw new IOException(dir);
        var lines = File.ReadAllLines(item.Path).ToList();
        var start = lines.IndexOf("[Desktop Entry]");
        if (start < 0 || Disabled(lines) != item.Disabled) throw new IOException(item.Path);
        const string tag = "X-Purge-Override=true";
        if (own && item.Disabled && lines.Contains(tag))
        {
            if (!lines.SequenceEqual(new[] { "[Desktop Entry]", "Type=Application", "Name=" + item.Title, "Hidden=true", tag }))
                throw new IOException(path);
            File.Delete(path);
            return path;
        }
        if (!own)
        {
            if (item.Disabled) throw new IOException(item.Path);
            lines = ["[Desktop Entry]", "Type=Application", "Name=" + item.Title, "Hidden=true", tag];
        }
        else
        {
            for (int i = start + 1; i < lines.Count && !lines[i].StartsWith('[');)
                if (lines[i].StartsWith("Hidden=") || lines[i].StartsWith("X-GNOME-Autostart-enabled="))
                    lines.RemoveAt(i);
                else i++;
            lines.Insert(start + 1, item.Disabled ? "Hidden=false" : "Hidden=true");
        }
        var tmp = Path.Combine(dir, ".purge-" + Guid.NewGuid());
        try
        {
            File.WriteAllLines(tmp, lines);
            if (OperatingSystem.IsLinux()) File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            if (own && File.GetLastWriteTimeUtc(path) != item.Modified) throw new IOException(path);
            File.Move(tmp, path, own);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
        return path;
    }
}

sealed partial class Shell
{
    bool maintenance, gridApps = true, byName;
    string filterType = "";
    LargeKind largeKind = LargeKind.All;

    async Task SwitchStartup(Item item)
    {
        if (Program.Capture != null || !OperatingSystem.IsLinux()) return;
        var label = item.Disabled ? T("Activer", "Enable") : T("Désactiver", "Disable");
        if (!await Ask(label + " · " + item.Title, T("Changer le démarrage à la prochaine connexion ?\n", "Change startup at next sign-in?\n") + item.Path, label)) return;
        try
        {
            Autostart.Change(new DesktopPaths(home, true).Config, item);
            var fresh = await Task.Run(() => new Scanner(home, long.MaxValue, settings.Days, french: settings.French).Startup(default));
            scan?.Rows.RemoveAll(x => x.Page == Page.Startup);
            scan?.Rows.AddRange(fresh);
            status = item.Title + (item.Disabled ? T(" : activée à la prochaine connexion", ": enabled at next sign-in") : T(" : désactivée à la prochaine connexion", ": disabled at next sign-in"));
        }
        catch (Exception e) { status = T("Modification refusée : ", "Change refused: ") + e.Message; }
        Paint();
    }

    async Task Manage(Item item)
    {
        if (Program.Capture != null || !OperatingSystem.IsLinux()) return;
        string id = Path.GetFileNameWithoutExtension(item.Path);
        if (!await Ask(T("Gérer l’application", "Manage application"), item.Title + "\n" +
            T("Vérifiez l’application dans la logithèque et confirmez la désinstallation sur sa fiche.",
              "Check the app in the software center and confirm removal on its details page."), T("Ouvrir", "Open"))) return;
        if (DesktopMeta.ResolveSoftwareCenter(id) is { } target)
            await RunResolvedTool(target.Tool, target.Args);
        else
        {
            status = T("Aucune logithèque détectée.", "No software center detected.");
            Paint();
        }
    }

    async Task RunTool(string toolName, params string[] args)
    {
        if (DesktopMeta.ResolveTool(toolName) is not { } resolved)
        {
            status = T("Outil introuvable : ", "Tool not found: ") + toolName;
            Paint();
            return;
        }
        await RunResolvedTool(resolved, args);
    }

    async Task RunResolvedTool(string executable, params string[] args)
    {
        if (Program.Capture != null || !OperatingSystem.IsLinux()) return;
        try
        {
            var info = new ProcessStartInfo(executable) { UseShellExecute = false };
            foreach (var arg in args) info.ArgumentList.Add(arg);
            using var job = Process.Start(info) ?? throw new IOException(executable);
            var bin = Path.GetFileName(executable);
            if (bin is "gnome-disks" or "gnome-software" or "plasma-discover" or "cosmic-store" or "pamac-manager") return;
            working = true; status = T("Opération en cours…", "Working…"); Paint();
            await job.WaitForExitAsync();
            status = job.ExitCode switch
            {
                0 => T("Opération terminée", "Operation complete"),
                126 or 127 when bin == "pkexec" => T("Autorisation refusée : rien n’a été modifié.", "Not authorized: nothing was changed."),
                var code => T($"Opération impossible (code {code})", $"Operation failed (code {code})")
            };
        }
        catch (Exception e) { status = T("Opération impossible : ", "Operation failed: ") + e.Message; }
        finally { working = false; }
        Paint();
    }

    Control Optimizer()
    {
        var result = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 14 };
        var tabs = Stack(5, true);
        // Maintenance and restore need no scan. The startup list does.
        if (scan == null) maintenance = true;
        else tabs.Children.Add(Btn(T("Applications au démarrage", "Startup apps") + "  " + Items(Page.Startup).Count(), () => { maintenance = false; Paint(); }, !maintenance));
        tabs.Children.Add(Btn(T("Maintenance système", "System maintenance"), () => { maintenance = true; Paint(); }, maintenance));
        result.Children.Add(tabs);
        var tools = Stack(12);
        void Tool(string name, string desc, string? bin, Action action, string? verb = null)
        {
            var info = Stack(4); info.Children.Add(Text(name, 14, Ink, true)); info.Children.Add(Note(desc));
            bool installed = bin == null || DesktopMeta.ResolveTool(bin) != null || Program.Capture != null;
            var run = Btn(installed ? verb ?? T("Exécuter", "Run") : T("Indisponible", "Unavailable"), action);
            run.IsEnabled = installed; Named(run, name + " · " + (verb ?? T("Exécuter", "Run")), false);
            tools.Children.Add(Card(Row(info, run)));
        }
        Tool(T("Cache des polices", "Font cache"), T("Actualiser l’index des polices accessibles.", "Refresh the font index."), "fc-cache", () => _ = RunTool("fc-cache", "-f"));
        Tool(T("Base des applications", "Application database"), T("Mettre à jour les associations MIME personnelles.", "Refresh user MIME associations."),
            "update-desktop-database", () => _ = RunTool("update-desktop-database", Path.Combine(new DesktopPaths(home, true).Data, "applications")));
        Tool(T("Utilitaire de disques", "Disk utility"), T("Examiner les volumes dans Disques de GNOME.", "Inspect volumes in GNOME Disks."), "gnome-disks", () => _ = RunTool("gnome-disks"), T("Ouvrir", "Open"));
        Tool(T("Corbeille", "Trash"), T("Examiner les fichiers et restaurer une sélection.", "Review files and restore a selection."), null, () => _ = RestoreAsync(), T("Examiner", "Review"));
        // Optional tools are listed only when installed. Root ones go through pkexec (polkit prompt).
        void Maintain(string name, string desc, string bin, bool root, params string[] args)
        {
            if (Program.Capture == null && (DesktopMeta.ResolveTool(bin) == null || root && DesktopMeta.ResolveTool("pkexec") == null)) return;
            Tool(name, desc, bin, async () =>
            {
                if (!await Ask(name, desc + "\n\n" + bin + " " + string.Join(' ', args), T("Exécuter", "Run"))) return;
                if (!root) await RunTool(bin, args);
                else if (DesktopMeta.ResolveTool(bin) is { } full) await RunTool("pkexec", [full, .. args]);
            });
        }
        Maintain(T("Runtimes Flatpak inutilisés", "Unused Flatpak runtimes"), T("Désinstaller les runtimes qu’aucune application n’utilise.", "Remove runtimes no app uses."),
            "flatpak", false, "uninstall", "--unused", "-y", "--noninteractive");
        Maintain(T("Journaux système", "System journal"), T("Garder deux semaines de journaux systemd.", "Keep two weeks of systemd logs."),
            "journalctl", true, "--vacuum-time=2weeks");
        Maintain(T("Anciennes révisions Snap", "Old Snap revisions"), T("Ne garder que 2 révisions par snap (appliqué à la prochaine mise à jour).", "Keep only 2 revisions per snap (applied at next refresh)."),
            "snap", true, "set", "system", "refresh.retain=2");
        Maintain(T("Cache APT", "APT cache"), T("Supprimer les paquets .deb déjà installés du cache.", "Remove downloaded .deb packages from the cache."), "apt-get", true, "clean");
        Maintain(T("Cache DNF", "DNF cache"), T("Supprimer les paquets RPM téléchargés.", "Remove downloaded RPM packages."), "dnf", true, "clean", "packages");
        Maintain(T("Cache pacman", "pacman cache"), T("Garder les 2 dernières versions de chaque paquet.", "Keep the last 2 versions of each package."), "paccache", true, "-rk2");
        Maintain(T("Images Docker orphelines", "Dangling Docker images"), T("Supprimer les images sans étiquette ni conteneur.", "Remove untagged images no container uses."), "docker", false, "image", "prune", "-f");
        Maintain(T("Images Podman orphelines", "Dangling Podman images"), T("Supprimer les images sans étiquette ni conteneur.", "Remove untagged images no container uses."), "podman", false, "image", "prune", "-f");
        var content = maintenance ? Scroll(tools) : Listing();
        Grid.SetRow(content, 1); result.Children.Add(content); return result;
    }

    Control AppIconBox(Item item, double size)
    {
        var bmp = DesktopMeta.LoadIcon(item.IconPath);
        Control inner = bmp != null
            ? new Image { Source = bmp, Width = size - 14, Height = size - 14, Stretch = Stretch.Uniform }
            : Text(item.Title.Length > 0 ? System.Globalization.StringInfo.GetNextTextElement(item.Title) : "·", size * 0.44, Accent, true);
        inner.HorizontalAlignment = HorizontalAlignment.Center;
        inner.VerticalAlignment = VerticalAlignment.Center;
        return new Border { CornerRadius = new(size * 0.24), Background = Line, Width = size, Height = size, Child = inner, HorizontalAlignment = HorizontalAlignment.Center };
    }

    Control AppTile(Item item)
    {
        var panel = Stack(11);
        panel.HorizontalAlignment = HorizontalAlignment.Center;
        panel.Children.Add(AppIconBox(item, 54));
        var title = Text(item.Title, 13, Ink, true); title.MaxWidth = 134; title.HorizontalAlignment = HorizontalAlignment.Center;
        panel.Children.Add(title);
        var manage = Btn(T("Gérer", "Manage") + "  ↗", () => _ = Manage(item));
        manage.HorizontalAlignment = HorizontalAlignment.Center;
        panel.Children.Add(manage);
        var card = Card(panel, 13); card.Width = 156; card.Margin = new(0, 0, 11, 11);
        ToolTip.SetTip(card, item.Path);
        return card;
    }
}
