using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using PurgeWin.Services;

namespace Purge.Linux;

class Program : Application
{
    public static string? Capture;
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--self-test"]) return Checks.Run();
        if (args is ["--scheduled-clean"]) return Schedule.Run();
        if (args is ["--capture", var dir]) Capture = Path.GetFullPath(dir);
        if (Capture == null && (!OperatingSystem.IsLinux() || UnixFile.geteuid() == 0))
        {
            Console.Error.WriteLine("Run Purge as a regular Linux desktop user.");
            return 1;
        }
        // The window class ties the dock icon to purge-linux.desktop (StartupWMClass).
        return AppBuilder.Configure<Program>().UsePlatformDetect()
            .With(new X11PlatformOptions { WmClass = "purge-linux" }).StartWithClassicDesktopLifetime(args);
    }
    public override void Initialize() => Styles.Add(new FluentTheme());
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime life) life.MainWindow = new Shell();
        base.OnFrameworkInitializationCompleted();
    }
}
