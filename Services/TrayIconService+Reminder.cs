using System.Diagnostics;
using System.Runtime.InteropServices;
using PurgeWin.Utilities;

namespace PurgeWin.Services;

public sealed partial class TrayIconService
{
    private const uint NIF_INFO = 0x00000010;
    private const uint NIN_BALLOONUSERCLICK = 0x0405;

    internal void ShowBalloon(string title, string text)
    {
        if (!_installed || _disposed) return;
        var data = new NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATA>(), hWnd = _hWnd, uID = 1, uFlags = NIF_INFO,
            szInfoTitle = title, szInfo = text, dwInfoFlags = 1,
        };
        Shell_NotifyIcon(NIM_MODIFY, ref data);
    }

    internal static async Task ShowScheduledReminderAsync()
    {
        // A temporary, never-activated HWND lets Explorer own the reminder.
        var host = new Microsoft.UI.Xaml.Window();
        var hWnd = WinRT.Interop.WindowNative.GetWindowHandle(host);
        var clicked = new TaskCompletionSource();
        SubclassProc proc = (window, message, wParam, lParam, _, _) =>
        {
            if (message == WM_TRAYCALLBACK && (uint)(lParam.ToInt64() & 0xFFFF) is NIN_BALLOONUSERCLICK or WM_LBUTTONUP)
                clicked.TrySetResult();
            return DefSubclassProc(window, message, wParam, lParam);
        };
        SetWindowSubclass(hWnd, proc, (UIntPtr)102, IntPtr.Zero);
        var data = new NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATA>(), hWnd = hWnd,
            uID = 2, uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_INFO, uCallbackMessage = WM_TRAYCALLBACK,
            szTip = "Purge", dwInfoFlags = 1, hIcon = LoadTrayIcon(),
            szInfoTitle = Loc.T("Purge · Nettoyage planifié", "Purge · Scheduled cleanup"),
            szInfo = Loc.T("Cliquez ici pour vérifier les fichiers proposés. Rien n’est supprimé sans vous.",
                "Click here to review the suggested files. Nothing is removed without you.")
        };
        try
        {
            if (Shell_NotifyIcon(NIM_ADD, ref data))
                await Task.WhenAny(clicked.Task, Task.Delay(TimeSpan.FromSeconds(20)));
            if (clicked.Task.IsCompleted && Environment.ProcessPath is { } exe)
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false })?.Dispose();
        }
        finally
        {
            Shell_NotifyIcon(NIM_DELETE, ref data);
            RemoveWindowSubclass(hWnd, proc, (UIntPtr)102);
            if (data.hIcon != IntPtr.Zero) DestroyIcon(data.hIcon);
            host.Close();
            GC.KeepAlive(proc);
        }
    }

    // The notification area is 16 px at 100 % scale, 32 px at 200 %.
    private static IntPtr LoadTrayIcon() =>
        LoadImage(IntPtr.Zero, Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"),
            1, GetSystemMetrics(49), GetSystemMetrics(50), 0x00000010);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
}
