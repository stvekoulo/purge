using System.Runtime.InteropServices;
using PurgeWin.Utilities;

namespace PurgeWin.Services;

internal static class FatalError
{
    private static int _reporting;

    [DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(IntPtr owner, string text, string caption, uint flags);

    /// <param name="startup">Only a failure to load the interface points to a damaged install.</param>
    public static void Exit(string source, Exception exception, bool showDialog = true, bool startup = true)
    {
        App.LogCrash(source, exception);
        bool headless = Environment.GetCommandLineArgs().Any(a =>
            a.Equals("--scheduled-clean", StringComparison.OrdinalIgnoreCase)
            || a.Equals("--uninstall-cleanup", StringComparison.OrdinalIgnoreCase));
        if (showDialog && !headless && Interlocked.Exchange(ref _reporting, 1) == 0)
        {
            try
            {
                // Native UI remains usable even when WinUI/XAML cannot load.
                MessageBox(IntPtr.Zero,
                    (startup ? Loc.T("Purge ne peut pas afficher son interface.", "Purge cannot display its interface.")
                        : Loc.T("Purge a rencontré une erreur inattendue et doit se fermer.", "Purge hit an unexpected error and must close.")) + "\n\n"
                    + exception.Message + "\n\n"
                    + Loc.T("Journal", "Log") + " : %LOCALAPPDATA%\\Purge\\crash.log\n\n"
                    + (startup ? Loc.T("Réinstallez la dernière version complète de Purge.", "Reinstall the latest full version of Purge.")
                        : Loc.T("Relancez Purge. Les éléments déjà déplacés sont dans la Corbeille.",
                            "Start Purge again. Items already moved are in the Recycle Bin.")),
                    Loc.T("Purge — Erreur", "Purge — Error"), 0x10 | 0x10000); // MB_ICONERROR | MB_SETFOREGROUND
            }
            catch { /* Logging and termination must still work without a desktop. */ }
        }
        Environment.Exit(1);
    }
}
