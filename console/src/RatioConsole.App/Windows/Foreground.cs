using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace RatioConsole.App.Windows;

/// <summary>
/// Holt ein Fenster zuverlässig nach vorn. Windows erlaubt SetForegroundWindow nur dem Programm mit der letzten
/// Eingabe; ein kurzer simulierter Alt-Druck hebt diese Sperre auf, ohne dass ein Menü aufgeht.
/// </summary>
public static class Foreground
{
    private const int SW_SHOW = 5;
    private const int SW_RESTORE = 9;
    private const byte VK_MENU = 0x12;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    public static void BringToFront(Window window)
    {
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Maximized;
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        if (GetForegroundWindow() == handle) return;
        // SW_RESTORE würde das maximierte Vollbildfenster auf Normalgröße verkleinern.
        ShowWindow(handle, SW_SHOW);
        UnlockAndActivate(handle);
        window.Activate();
    }

    /// <summary>Fenster eines anderen Programms, etwa des laufenden Spiels; nur ein minimiertes wird wiederhergestellt.</summary>
    public static void BringToFront(IntPtr handle)
    {
        if (GetForegroundWindow() == handle) return;
        if (IsIconic(handle)) ShowWindow(handle, SW_RESTORE);
        UnlockAndActivate(handle);
    }

    public static bool IsForeground(Window window) =>
        GetForegroundWindow() == new WindowInteropHelper(window).Handle;

    /// <summary>Prozess des Fensters im Vordergrund; null, wenn keines vorn ist (etwa während einer UAC-Abfrage).</summary>
    public static int? ForegroundProcessId()
    {
        var handle = GetForegroundWindow();
        if (handle == IntPtr.Zero) return null;
        GetWindowThreadProcessId(handle, out uint processId);
        return processId == 0 ? null : (int)processId;
    }

    /// <summary>Fenster, das gerade vorn ist (Spiel, Edge, Explorer), um es später zurückzugeben.</summary>
    public static IntPtr Capture() => GetForegroundWindow();

    /// <summary>
    /// Gibt einem gemerkten Fenster den Vordergrund zurück. Spiele im exklusiven Vollbild minimieren sich, wenn die
    /// Konsole nach vorn kommt; sie werden deshalb erst wiederhergestellt.
    /// </summary>
    /// <returns>false, wenn das Fenster nicht mehr existiert.</returns>
    public static bool Restore(IntPtr handle)
    {
        if (handle == IntPtr.Zero || !IsWindow(handle)) return false;
        if (IsIconic(handle)) ShowWindow(handle, SW_RESTORE);
        return SetForegroundWindow(handle);
    }

    private static void UnlockAndActivate(IntPtr handle)
    {
        keybd_event(VK_MENU, 0, 0, UIntPtr.Zero);
        keybd_event(VK_MENU, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        SetForegroundWindow(handle);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
}
