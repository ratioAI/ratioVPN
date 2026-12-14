using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace RatioConsole.App.Windows;

/// <summary>
/// Schließt Dialoge fremder Prozesse, die dem Konsolenfenster gehören, etwa eine Dateiauswahl des WebView2-Browsers.
/// Solange so ein Dialog offen ist, ist die Konsole gesperrt und kein Controller-Knopf erreicht ihn.
/// </summary>
public static class OwnedDialogs
{
    private const uint GW_OWNER = 4;
    private const uint WM_CLOSE = 0x0010;

    /// <returns>Anzahl der Dialoge, die zum Schließen aufgefordert wurden.</returns>
    public static int CloseForeign(Window owner)
    {
        var ownerHandle = new WindowInteropHelper(owner).Handle;
        if (ownerHandle == IntPtr.Zero) return 0;
        uint ownProcess = (uint)Environment.ProcessId;
        int closed = 0;
        EnumWindows((handle, _) =>
        {
            if (!IsWindowVisible(handle) || GetWindow(handle, GW_OWNER) != ownerHandle) return true;
            GetWindowThreadProcessId(handle, out uint process);
            if (process == ownProcess) return true;
            // WM_CLOSE entspricht bei Standarddialogen „Abbrechen“; nichts wird gespeichert oder geöffnet.
            PostMessage(handle, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            closed++;
            return true;
        }, IntPtr.Zero);
        return closed;
    }

    private delegate bool EnumWindowsProc(IntPtr handle, IntPtr parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr handle);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr handle, uint command);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr handle, uint message, IntPtr wParam, IntPtr lParam);
}
