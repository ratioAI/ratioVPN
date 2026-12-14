using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace RatioConsole.App.Windows;

/// <summary>Legt Overlay und schwarzes Fenster über die Konsole: im Vollbild über deren ganzen Bildschirm.</summary>
public static class ScreenPlacement
{
    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const uint SWP_NOACTIVATE = 0x0010;
    private static readonly IntPtr HWND_TOPMOST = new(-1);

    public static void Cover(Window window, Window console)
    {
        if (console.WindowState == WindowState.Normal)
        {
            // Im Fenstermodus (Entwicklung, Vorschau) deckt das Overlay nur das Konsolenfenster ab. Minimiert
            // (Desktop-Modus) zählt der Bildschirm, auf dem die Konsole zuletzt lag.
            window.Left = console.Left;
            window.Top = console.Top;
            window.Width = console.ActualWidth;
            window.Height = console.ActualHeight;
            return;
        }
        var handle = new WindowInteropHelper(window).EnsureHandle();
        var monitor = MonitorFromWindow(new WindowInteropHelper(console).Handle, MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info)) return;
        var bounds = info.Monitor;
        // Gerätepixel direkt setzen, damit unterschiedliche DPI-Werte je Bildschirm keine Rolle spielen.
        SetWindowPos(handle, HWND_TOPMOST, bounds.Left, bounds.Top, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top, SWP_NOACTIVATE);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int Size;
        public RECT Monitor;
        public RECT WorkArea;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);
}
