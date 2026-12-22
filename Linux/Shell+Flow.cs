using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.LogicalTree;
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

    // Every change rebuilds the page. Keyboard focus goes back to the control of the same name.
    void RestoreFocus(Control? before)
    {
        static string? Key(Control c) => AutomationProperties.GetName(c) ?? ((c as ContentControl)?.Content as TextBlock)?.Text ?? (c as TextBox)?.Watermark;
        if (before == null || Key(before) is not { Length: > 0 } key) return;
        var method = before.Classes.Contains(":focus-visible") ? NavigationMethod.Tab : NavigationMethod.Unspecified;
        Dispatcher.UIThread.Post(() =>
        {
            var same = (Content as Control)?.GetLogicalDescendants().OfType<Control>().FirstOrDefault(c => c.Focusable && Key(c) == key);
            same?.Focus(method);
            if (same is TextBox box) box.CaretIndex = box.Text?.Length ?? 0;
        }, DispatcherPriority.Loaded);
    }

    void SetLanguage(bool french)
    {
        settings.French = french;
        status = ""; updateMessage = null;
        foreach (var results in new[] { scan, previous }) if (results != null) Texts.Translate(results.Rows, french);
        cacheDetail = null; selected.Clear();
        Save();
    }

    /// Results of another folder are never shown under the new one.
    void SetScope(string? folder)
    {
        if (scope != folder) scan = null;
        scope = folder;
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
        previous = scan;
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
            bool french = settings.French;
            var scanner = new Scanner(home, settings.Limit * 1000000L, settings.Days, scope: scope,
                excluded: settings.ExcludedPaths, french: french, onProgress: OnProgress);
            var result = await Task.Run(() => scanner.Run(work.Token));
            work.Token.ThrowIfCancellationRequested();
            scan = result;
            if (french != settings.French) Texts.Translate(scan.Rows, settings.French);
            int skipped = scan.Skipped;
            status = page != Page.Home ? "" : T("Analysé à ", "Scanned at ") + DateTime.Now.ToShortTimeString()
                + (skipped == 0 ? "" : T($" · {skipped} dossier{S(skipped)} ignoré{S(skipped)}", $" · {skipped} folder{S(skipped)} skipped"));
        }
        catch (OperationCanceledException)
        {
            scan = previous;
            status = T("Analyse annulée", "Scan cancelled") + (scan == null ? "" : T(" · résultats précédents conservés", " · previous results kept"));
        }
        catch (Exception ex) { scan = previous; status = T("Analyse impossible : ", "Scan failed: ") + ex.Message; }
        finally { running = null; previous = null; Paint(); }
    }
}
