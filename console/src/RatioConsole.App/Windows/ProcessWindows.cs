using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace RatioConsole.App.Windows;

/// <summary>Findet das Hauptfenster eines laufenden Spiels, um es wieder nach vorn zu holen.</summary>
public static class ProcessWindows
{
    private const uint GW_OWNER = 4;
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;

    private delegate bool EnumWindowsProc(IntPtr handle, IntPtr parameter);

    /// <summary>
    /// Oberstes sichtbares Fenster ohne Besitzer, das kein Werkzeugfenster ist; IntPtr.Zero, wenn keiner der Prozesse
    /// eines zeigt. EnumWindows liefert in Z-Reihenfolge, das zuletzt aktive kommt also zuerst.
    /// </summary>
    public static IntPtr FindMainWindow(IReadOnlySet<int> processIds)
    {
        var found = IntPtr.Zero;
        EnumWindows((handle, _) =>
        {
            if (!IsMainWindow(handle)) return true;
            GetWindowThreadProcessId(handle, out uint processId);
            if (!processIds.Contains((int)processId)) return true;
            found = handle;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    private static bool IsMainWindow(IntPtr handle) =>
        IsWindowVisible(handle) &&
        GetWindow(handle, GW_OWNER) == IntPtr.Zero &&
        (GetWindowLong(handle, GWL_EXSTYLE) & WS_EX_TOOLWINDOW) == 0;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint command);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr hWnd, int index);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
}
