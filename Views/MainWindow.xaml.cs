using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using PurgeWin.Services;
using PurgeWin.Theme;
using PurgeWin.Utilities;
using PurgeWin.ViewModels;

namespace PurgeWin.Views;

public sealed partial class MainWindow : Window
{
    private OverviewView? _overviewView;
    private EverythingElseView? _everythingElseView;
    private AppCachesView? _appCachesView;
    private DevToolsView? _devToolsView;
    private LargeFilesView? _largeFilesView;
    private OneDriveView? _oneDriveView;
    private UninstallerView? _uninstallerView;
    private OptimizationView? _optimizationView;
    private SettingsView? _settingsView;
    private AboutView? _aboutView;
    private AppWindow? _appWindow;
    private TrayIconService? _trayIcon;

    public MainWindow()
    {
        var store = PurgeStore.Shared;
        store.Attach(DispatcherQueue);
        InitializeComponent();
        RootGrid.PreviewKeyDown += OnScanListKey;
        ConfigureWindow();

        store.RefreshDisk();
        store.PropertyChanged += OnStoreChanged;
        Loc.LanguageChanged += SyncSidebarTexts;
        ThemeBrushes.ThemeChanged += OnThemeUpdated;
        ThemeBrushes.ThemeChanged += store.RefreshAllFilteredViews; // badges hold the colours of the previous theme
        // Fires for a manual switch and for a Windows switch while following the system.
        RootGrid.ActualThemeChanged += (_, _) => { ThemeBrushes.UpdateWindowTitleBar(this); ThemeBrushes.NotifyThemeChanged(); };
        SettingsView.ReplayOnboardingRequested += () => OnboardingControl.ShowWelcome();

        ThemeBrushes.ApplyAppearance(store.Settings.Appearance, this);
        InitLogoAnimation();
        SyncSidebarTexts();
        UpdateActiveTabUI();
        UpdateTrashSummary();
        UpdateBadges();
        InitializeUpdateDetection();

#if PURGE_UX_TEST
        if (Environment.GetCommandLineArgs().Contains("--scope-probe"))
        {
            _ = ScopeIntegrationProbe.RunAsync(this);
            return;
        }
#endif

#if PURGE_UPDATE_PREVIEW
        _ = UpdateService.Shared.CheckAsync();
#else

        bool isSelfTest = Environment.GetCommandLineArgs().Any(a => string.Equals(a, "--selftest", StringComparison.OrdinalIgnoreCase));
        if (!store.Settings.HasCompletedOnboarding && !isSelfTest)
            OnboardingControl.ShowWelcome();

        if (isSelfTest)
            _ = RunSelfTestAsync();
        else
        {
            Activated += OnScheduleActivation;
            ConfigureDeletedApps();
            _ = store.ScanEverythingAsync(force: false); // reuse results younger than a day
        }
#endif
    }

    private Microsoft.UI.System.ThemeSettings? _themeSettings; // kept alive for its Changed event

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    private void ConfigureWindow()
    {
        Title = "Purge";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarDragRegion);

        var hWnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        RecycleBin.Owner = hWnd;
        var windowId = Win32Interop.GetWindowIdFromWindow(hWnd);
        var appWindow = AppWindow.GetFromWindowId(windowId);

        _themeSettings = Microsoft.UI.System.ThemeSettings.CreateForWindowId(windowId);
        ThemeBrushes.HighContrast = _themeSettings.HighContrast;
        _themeSettings.Changed += (s, _) =>
        {
            ThemeBrushes.HighContrast = s.HighContrast;
            ThemeBrushes.UpdateWindowTitleBar(this);
            ThemeBrushes.NotifyThemeChanged();
        };
        // XamlRoot does not exist yet: ask the window itself for its scale.
        var scale = Math.Max(1, GetDpiForWindow(hWnd) / 96.0);

        if (appWindow is not null)
        {
            _appWindow = appWindow;
            _trayIcon = new TrayIconService(hWnd, appWindow, NavigateToTab);
            appWindow.Closing += OnAppWindowClosing;
            Closed += (_, _) => _trayIcon?.Dispose();

            var icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
            if (File.Exists(icoPath)) appWindow.SetIcon(icoPath);
            if (appWindow.TitleBar is { } tb && AppWindowTitleBar.IsCustomizationSupported())
            {
                tb.ExtendsContentIntoTitleBar = true;
                tb.PreferredHeightOption = TitleBarHeightOption.Standard;
                var h = Math.Max(38, tb.Height / scale); // tb.Height is in physical pixels
                TitleBarRow.Height = new GridLength(h);
                TitleBarDragRegion.Height = h;
            }
            var displayArea = DisplayArea.GetFromWindowId(windowId, DisplayAreaFallback.Primary);
            if (displayArea is not null)
            {
                var area = displayArea.WorkArea;
                if (appWindow.Presenter is OverlappedPresenter presenter)
                {
                    presenter.PreferredMinimumWidth = Math.Min(area.Width, (int)(860 * scale));
                    presenter.PreferredMinimumHeight = Math.Min(area.Height, (int)(560 * scale));
                }
                int width = Math.Min(area.Width, (int)(1200 * scale));
                int height = Math.Min(area.Height, (int)(857 * scale));
                appWindow.MoveAndResize(new Windows.Graphics.RectInt32(
                    area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
            }
        }
    }

    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_trayIcon is { IsExiting: true }) return;
        var cmdArgs = Environment.GetCommandLineArgs();
        if (cmdArgs.Any(a => a.Equals("--selftest", StringComparison.OrdinalIgnoreCase))) return;

        args.Cancel = true;
        _appWindow?.Hide();
        var store = PurgeStore.Shared;
        if (store.Settings.TrayHintShown) return;
        store.Settings.TrayHintShown = true;
        store.SaveSettings();
        _trayIcon?.ShowBalloon(Loc.T("Purge reste ouvert ici", "Purge is still running here"),
            Loc.T("Cliquez sur l’icône pour le rouvrir. Clic droit, puis « Quitter Purge » pour le fermer.",
                "Click the icon to open it again. Right-click, then “Quit Purge” to close it."));
    }

    public void BringToFront() => _trayIcon?.ShowWindow();

    public void NavigateToTab(AppTab tab)
    {
        BringToFront();
        PurgeStore.Shared.SelectedTab = tab;
    }

    private void OnThemeUpdated()
    {
        bool dark = ThemeBrushes.IsDarkTheme(RootGrid);
        IconThemeToggle.Glyph = dark ? "\uE706" : "\uE708"; // Sun in dark mode, Moon in light mode
        UpdateActiveTabUI();
    }

    private void OnStoreChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (DispatcherQueue is { } q && !q.HasThreadAccess)
        {
            q.TryEnqueue(() => OnStoreChanged(sender, e));
            return;
        }

        if (e.PropertyName == nameof(PurgeStore.LastCleanOutcome)) SyncRecap();
        if (e.PropertyName is nameof(PurgeStore.SelectedTab) or nameof(PurgeStore.OverviewPage))
            UpdateActiveTabUI();
        else if (e.PropertyName is nameof(PurgeStore.TrashBytes) or nameof(PurgeStore.TrashItemCount))
            UpdateTrashSummary();
        else if (e.PropertyName is nameof(PurgeStore.CacheBytes) or nameof(PurgeStore.DevBytes)
                 or nameof(PurgeStore.LargeFileBytes) or nameof(PurgeStore.OneDriveLocalBytes)
                 or nameof(PurgeStore.LeftoverBytes) or nameof(PurgeStore.InstalledAppBytes)
                 or nameof(PurgeStore.EnabledStartupCount) or nameof(PurgeStore.DiskFree))
            UpdateBadges();
        else if (e.PropertyName is nameof(PurgeStore.IsCleaning) or nameof(PurgeStore.CleaningLabel))
        {
            UpdateLogoCleaningState();
            RefreshUpdateUI();
        }
    }
}
