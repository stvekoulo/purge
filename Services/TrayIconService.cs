using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using PurgeWin.Utilities;
using PurgeWin.ViewModels;

namespace PurgeWin.Services;

public sealed partial class TrayIconService : IDisposable
{
    private readonly IntPtr _hWnd;
    private readonly AppWindow _appWindow;
    private readonly Action<AppTab>? _navigate;
    private readonly SubclassProc _subclassProc;
    private IntPtr _hIcon = IntPtr.Zero;
    private bool _installed, _disposed;
    public bool IsExiting { get; private set; }

    public TrayIconService(IntPtr hWnd, AppWindow appWindow, Action<AppTab>? navigate = null)
    {
        _hWnd = hWnd;
        _appWindow = appWindow;
        _navigate = navigate;
        _subclassProc = WndProc;
        Install();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Dispose();
    }

    // Explorer broadcasts this when it (re)creates the taskbar: after a crash, or at
    // sign-in when Purge started first. Every icon must then be added again.
    private static readonly uint TaskbarCreated = RegisterWindowMessage("TaskbarCreated");

    private void Install()
    {
        var icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        if (File.Exists(icoPath))
            _hIcon = LoadImage(IntPtr.Zero, icoPath, 1, 16, 16, 0x00000010);
        AddIcon();
        SetWindowSubclass(_hWnd, _subclassProc, (UIntPtr)101, IntPtr.Zero);
    }

    private void AddIcon()
    {
        var nid = new NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _hWnd,
            uID = 1,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
            uCallbackMessage = WM_TRAYCALLBACK,
            hIcon = _hIcon,
            szTip = "Purge"
        };
        _installed = Shell_NotifyIcon(NIM_ADD, ref nid);
    }

    public void UpdateTooltip(string tip)
    {
        if (!_installed || _disposed) return;
        var nid = new NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _hWnd,
            uID = 1,
            uFlags = NIF_TIP,
            szTip = tip.Length > 120 ? tip[..120] : tip
        };
        Shell_NotifyIcon(NIM_MODIFY, ref nid);
    }

    internal static async Task ShowScheduledReminderAsync()
    {
        // A temporary, never-activated HWND lets Explorer own the reminder.
        var host = new Microsoft.UI.Xaml.Window();
        var data = new NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = WinRT.Interop.WindowNative.GetWindowHandle(host),
            uID = 2, uFlags = NIF_ICON | NIF_TIP | 0x10, szTip = "Purge", dwInfoFlags = 1,
            hIcon = LoadImage(IntPtr.Zero, Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"),
                1, 16, 16, 0x00000010),
            szInfoTitle = Loc.T("Purge · Nettoyage planifié", "Purge · Scheduled cleanup"),
            szInfo = Loc.T("Ouvrez Purge pour le nettoyage prévu.", "Open Purge for your scheduled cleanup.")
        };
        try
        {
            if (Shell_NotifyIcon(NIM_ADD, ref data)) await Task.Delay(TimeSpan.FromSeconds(12));
        }
        finally
        {
            Shell_NotifyIcon(NIM_DELETE, ref data);
            if (data.hIcon != IntPtr.Zero) DestroyIcon(data.hIcon);
            host.Close();
        }
    }

    public void ShowWindow()
    {
        _appWindow.Show();
        App.CurrentWindow?.Activate(); // first display after a --tray start
        if (IsIconic(_hWnd)) ShowWindow(_hWnd, SW_RESTORE); // keep a maximized window maximized
        SetForegroundWindow(_hWnd);
    }

    public void ExitApplication()
    {
        // Quitting now would cut a move to the Recycle Bin in half.
        if (PurgeStore.Shared.IsCleaning) return;
        IsExiting = true;
        Dispose();
        Microsoft.UI.Xaml.Application.Current.Exit();
    }

    private void ShowContextMenu()
    {
        var hMenu = CreatePopupMenu();
        if (hMenu == IntPtr.Zero) return;
        var s = PurgeStore.Shared;
        var statusLine = Loc.T(
            $"Espace libre : {ByteFormatter.Format(s.DiskFree)} · Corbeille : {ByteFormatter.Format(s.TrashBytes)}",
            $"Free space: {ByteFormatter.Format(s.DiskFree)} · Recycle Bin: {ByteFormatter.Format(s.TrashBytes)}");
        AppendMenu(hMenu, MF_STRING | MF_GRAYED, UIntPtr.Zero, statusLine);
        AppendMenu(hMenu, MF_SEPARATOR, UIntPtr.Zero, string.Empty);
        AppendMenu(hMenu, MF_STRING, (UIntPtr)CMD_OPEN, Loc.T("Ouvrir Purge", "Open Purge"));
        AppendMenu(hMenu, MF_STRING, (UIntPtr)CMD_SCAN, Loc.T("Tout analyser", "Scan Everything"));
        if (s.SafeBytes > 0)
        {
            AppendMenu(hMenu, MF_STRING, (UIntPtr)CMD_QUICK_CLEAN,
                Loc.T($"Nettoyage rapide sûr ({ByteFormatter.Format(s.SafeBytes)})", $"Quick Safe Clean ({ByteFormatter.Format(s.SafeBytes)})"));
        }
        AppendMenu(hMenu, MF_SEPARATOR, UIntPtr.Zero, string.Empty);
        AppendMenu(hMenu, MF_STRING, (UIntPtr)CMD_CACHES, Loc.T("Caches d'applications", "App Caches"));
        AppendMenu(hMenu, MF_STRING, (UIntPtr)CMD_DEV_TOOLS, Loc.T("Outils de développement", "Developer Tools"));
        AppendMenu(hMenu, MF_STRING, (UIntPtr)CMD_LARGE, Loc.T("Fichiers volumineux", "Large Files"));
        if (s.IsOneDriveAvailable)
            AppendMenu(hMenu, MF_STRING, (UIntPtr)CMD_ONEDRIVE, "OneDrive");
        AppendMenu(hMenu, MF_STRING, (UIntPtr)CMD_UNINSTALLER, Loc.T("Désinstalleur", "Uninstaller"));
        AppendMenu(hMenu, MF_STRING, (UIntPtr)CMD_OPTIMIZATION, Loc.T("Optimisation & Démarrage", "Optimization & Startup"));
        AppendMenu(hMenu, MF_SEPARATOR, UIntPtr.Zero, string.Empty);
        AppendMenu(hMenu, MF_STRING, (UIntPtr)CMD_TRASH, Loc.T("Vider la Corbeille", "Empty Recycle Bin"));
        AppendMenu(hMenu, MF_STRING, (UIntPtr)CMD_SETTINGS, Loc.T("Réglages", "Settings"));
        AppendMenu(hMenu, MF_SEPARATOR, UIntPtr.Zero, string.Empty);
        AppendMenu(hMenu, s.IsCleaning ? MF_STRING | MF_GRAYED : MF_STRING, (UIntPtr)CMD_EXIT, Loc.T("Quitter Purge", "Quit Purge"));

        GetCursorPos(out var pt);
        SetForegroundWindow(_hWnd);
        TrackPopupMenuEx(hMenu, TPM_RIGHTBUTTON, pt.X, pt.Y, _hWnd, IntPtr.Zero);
        PostMessage(_hWnd, WM_NULL, IntPtr.Zero, IntPtr.Zero);
        DestroyMenu(hMenu);
    }

    private IntPtr WndProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass, IntPtr dwRefData)
    {
        if (uMsg == TaskbarCreated && !_disposed) AddIcon();
        else if (uMsg == WM_TRAYCALLBACK)
        {
            uint mouseMsg = (uint)(lParam.ToInt64() & 0xFFFF);
            if (mouseMsg is WM_LBUTTONUP or WM_LBUTTONDBLCLK)
            {
                ShowWindow();
                return IntPtr.Zero;
            }
            if (mouseMsg == WM_RBUTTONUP)
            {
                ShowContextMenu();
                return IntPtr.Zero;
            }
        }
        else if (uMsg == WM_COMMAND)
        {
            int cmdId = (int)(wParam.ToInt64() & 0xFFFF);
            if (cmdId == CMD_OPEN) { ShowWindow(); return IntPtr.Zero; }
            if (cmdId == CMD_SCAN) { ShowWindow(); _ = PurgeStore.Shared.ScanEverythingAsync(force: true); return IntPtr.Zero; }
            if (cmdId == CMD_QUICK_CLEAN || cmdId == CMD_TRASH)
            {
                ShowWindow();
                if (App.CurrentWindow is Views.MainWindow window)
                    window.DispatcherQueue.TryEnqueue(() => window.ReviewTrayAction(cmdId == CMD_TRASH));
                return IntPtr.Zero;
            }
            if (cmdId == CMD_CACHES) { _navigate?.Invoke(AppTab.AppCaches); return IntPtr.Zero; }
            if (cmdId == CMD_UNINSTALLER) { _navigate?.Invoke(AppTab.Uninstaller); return IntPtr.Zero; }
            if (cmdId == CMD_LARGE) { _navigate?.Invoke(AppTab.LargeFiles); return IntPtr.Zero; }
            if (cmdId == CMD_ONEDRIVE) { _navigate?.Invoke(AppTab.OneDrive); return IntPtr.Zero; }
            if (cmdId == CMD_OPTIMIZATION) { _navigate?.Invoke(AppTab.Optimization); return IntPtr.Zero; }
            if (cmdId == CMD_DEV_TOOLS) { _navigate?.Invoke(AppTab.DevTools); return IntPtr.Zero; }
            if (cmdId == CMD_SETTINGS) { _navigate?.Invoke(AppTab.Settings); return IntPtr.Zero; }
            if (cmdId == CMD_EXIT) { ExitApplication(); return IntPtr.Zero; }
        }
        return DefSubclassProc(hWnd, uMsg, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_installed)
        {
            var nid = new NOTIFYICONDATA { cbSize = Marshal.SizeOf<NOTIFYICONDATA>(), hWnd = _hWnd, uID = 1 };
            Shell_NotifyIcon(NIM_DELETE, ref nid);
            _installed = false;
        }
        RemoveWindowSubclass(_hWnd, _subclassProc, (UIntPtr)101);
        if (_hIcon != IntPtr.Zero) { DestroyIcon(_hIcon); _hIcon = IntPtr.Zero; }
    }
}
