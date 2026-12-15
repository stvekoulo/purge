using Avalonia;
using Avalonia.Media.Imaging;

namespace Purge.Linux;

sealed partial class Shell
{
    async Task CaptureAll()
    {
        string dir = Program.Capture!;
        Directory.CreateDirectory(dir);
        List<Item> items = [];
        void Add(Page p, string label, string path, long size, string? keeper = null, string? detail = null, LargeKind kind = LargeKind.Other, bool isDir = false, string? groupId = null) =>
            items.Add(new(p, label, "/home/demo/" + path, size, DateTime.UtcNow, Keeper: keeper,
                Eligible: p is Page.Large or Page.Cache or Page.Duplicates or Page.Dev, Detail: detail, Kind: kind, IsDir: isDir, GroupId: groupId));
        Add(Page.Cache, "Chromium", ".cache/chromium/Default/Cache/Cache_Data/example", 84300000, detail: "Cache web et bytecode V8 de Chromium.");
        Add(Page.Cache, "Cache pip (Python)", ".cache/pip/http-v2/10/example", 15200000, detail: "Archives wheels téléchargées par pip.");
        Add(Page.Dev, "studio  /  node_modules", "Code/studio/node_modules", 3100000000, detail: "Dépendances Node.js. Recréées avec npm install.", isDir: true);
        Add(Page.Dev, "atlas  /  target", "Code/atlas/target", 840000000, detail: "Artefacts compilés Rust/Cargo.", isDir: true);
        Add(Page.Large, "Ubuntu.iso", "Téléchargements/Ubuntu.iso", 5600000000, kind: LargeKind.DiskImage);
        Add(Page.Large, "Ollama · llama3.2:latest", ".ollama/models/manifests/registry.ollama.ai/library/llama3.2/latest", 2100000000, detail: "Ollama", kind: LargeKind.AiModel);
        Add(Page.Duplicates, "Archive.zip", "Téléchargements/Archive.zip", 540000000, "/home/demo/Documents/Archive.zip", groupId: "dup-1");
        Add(Page.Apps, "Firefox", ".local/share/applications/firefox.desktop", 0);
        Add(Page.Startup, "Nextcloud", ".config/autostart/nextcloud.desktop", 0);
        Add(Page.Apps, "Studio", ".local/share/applications/studio.desktop", 0);
        Add(Page.Apps, "Files", ".local/share/applications/org.gnome.Nautilus.desktop", 0);
        Add(Page.Apps, "Maps", ".local/share/flatpak/exports/share/applications/org.gnome.Maps.desktop", 0);
        for (int m = 1; m <= DateTime.Today.Month; m++)
            settings.Totals.Add(new(new DateTime(year, m, 1), m * 3, 125000000L * (1 + m * 7 % 11)));
        scan = new(items, 256000000000, 54000000000, 0, TrashBytes: 420000000, TrashCount: 4)
        {
            Folders = new()
            {
                ["/home/demo/Code"] = 3940000000, ["/home/demo/Code/studio"] = 3100000000,
                ["/home/demo/Code/atlas"] = 840000000, ["/home/demo/Téléchargements"] = 6140000000,
                ["/home/demo/.cache"] = 99500000, ["/home/demo/Documents"] = 540000000
            }
        };
        async Task Take(string name)
        {
            await Task.Delay(350);
            using var image = new RenderTargetBitmap(new PixelSize(Math.Max(1, (int)Bounds.Width), Math.Max(1, (int)Bounds.Height)));
            image.Render((Avalonia.Visual)Content!);
            image.Save(Path.Combine(dir, name + ".png"));
        }
        foreach (var p in Enum.GetValues<Page>().Append(Page.Home))
        {
            Go(p); await Take(p + (settings.Light ? "Light" : ""));
            if (p == Page.Home && !settings.Light) { ShowMap(); await Take("Map"); }
            if (p == Page.Cache) { cacheDetail = "Chromium"; Paint(); await Take("CacheDetail"); }
            if (p == Page.Startup) { maintenance = true; Paint(); await Take("Maintenance"); }
            if (p == Page.Settings) { recap = true; Paint(); await Take("Recap"); }
            if (p == Page.Apps) { gridApps = false; Paint(); await Take("AppsList"); }
            if (p == Page.About) { settings.Light = true; settings.French = false; }
        }
        Close();
    }
}
