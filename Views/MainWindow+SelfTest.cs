using PurgeWin.ViewModels;

namespace PurgeWin.Views;

public sealed partial class MainWindow
{
    private async Task RunSelfTestAsync()
    {
        var s = PurgeStore.Shared;
        // This pass runs on the user's own profile: the choices it goes through are put back.
        var (appearance, language) = (s.Settings.Appearance, s.Settings.Language);
        await Task.Delay(300);
        await s.ScanAppCachesAsync();
        await s.ScanDevToolsAsync();
        await s.ScanUninstallerAsync();
        await s.ScanEverythingElseAsync();

        foreach (var tab in Enum.GetValues<AppTab>())
        {
            s.SelectedTab = tab;
            await Task.Delay(120);
        }

        s.SelectedTab = AppTab.Overview;
        s.OverviewPage = OverviewSubPage.EverythingElse;
        await Task.Delay(150);
        s.OverviewPage = OverviewSubPage.Summary;
        s.SetAppearance("light");
        await Task.Delay(200);
        s.SetAppearance("dark");
        await Task.Delay(200);
        s.SetLanguage("en");
        await Task.Delay(150);
        s.SetLanguage("fr");
        await Task.Delay(150);
        s.SetAppearance(appearance);
        s.SetLanguage(language);
        Close();
    }
}
