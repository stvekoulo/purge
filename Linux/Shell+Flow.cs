using Avalonia.Input;
using Avalonia.Threading;
using System.Diagnostics;

namespace Purge.Linux;

sealed partial class Shell
{
    void OnShortcut(object? sender, KeyEventArgs e)
    {
        if (busy || OwnedWindows.Count > 0) return;
        if (e.Key == Key.Escape && (mapRoot != null || recap || cacheDetail != null))
        {
            if (cacheDetail != null) { cacheDetail = null; query = ""; offset = 0; Paint(); }
            else Go(page);
            e.Handled = true;
            return;
        }
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
        if (e.Key == Key.R)
        {
            if (running != null) running.Cancel();
            else _ = StartScan();
            e.Handled = true;
        }
        else if (e.Key == Key.F && searchBox != null)
        {
            searchBox.Focus();
            searchBox.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.OemComma)
        {
            Go(Page.Settings);
            e.Handled = true;
        }
        else if (e.Key is >= Key.D1 and <= Key.D7)
        {
            Go((Page)(e.Key - Key.D1));
            e.Handled = true;
        }
    }

    void Open(string path)
    {
        if (!OperatingSystem.IsLinux() || Program.Capture != null) return;
        if (DesktopMeta.ResolveTool("gio") is not { } gio)
        {
            status = T("Utilitaire gio introuvable.", "gio utility not found."); Paint(); return;
        }
        try { Process.Start(new ProcessStartInfo(gio) { ArgumentList = { "open", "--", path }, UseShellExecute = false })?.Dispose(); }
        catch { status = T("Ouverture impossible", "Cannot open folder"); Paint(); }
    }

    async Task StartScan()
    {
        if (Program.Capture != null || running != null) return;
        using var work = running = new();
        selected.Clear(); scan = null; offset = 0;
        status = T("Analyse… ", "Scanning… ") + BaseFolder; Paint();
        try
        {
            cacheDetail = null; filterType = ""; largeKind = LargeKind.All; query = "";
            long lastTick = 0;
            void OnProgress(string step)
            {
                long now = Environment.TickCount64;
                if (now - lastTick < 180) return;
                lastTick = now;
                var msg = T("Analyse : ", "Scanning: ") + step;
                Dispatcher.UIThread.Post(() => { status = msg; if (statusLine != null) statusLine.Text = msg; });
            }
            var scanner = new Scanner(home, settings.Limit * 1000000L, settings.Days, scope: scope,
                excluded: settings.ExcludedPaths, french: settings.French, onProgress: OnProgress);
            var result = await Task.Run(() => scanner.Run(work.Token));
            work.Token.ThrowIfCancellationRequested();
            scan = result;
            status = (page == Page.Home ? T("Analysé à ", "Scanned at ") + DateTime.Now.ToShortTimeString() : "") +
                (scan.Skipped > 0 ? $" · {scan.Skipped} " + T("ignorés", "skipped") : "");
        }
        catch (OperationCanceledException) { status = T("Analyse annulée", "Scan cancelled"); }
        catch (Exception ex) { status = ex.Message; }
        finally { running = null; Paint(); }
    }
}
