using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace RatioConsole.App.Windows;

/// <summary>
/// Schaltet den Bildschirm per SC_MONITORPOWER aus und an. Die Nachricht geht an das eigene schwarze Fenster
/// statt an HWND_BROADCAST, weil ein hängendes fremdes Fenster einen Broadcast und damit die Konsole blockieren würde.
/// </summary>
public static class MonitorPower
{
    private const uint WM_SYSCOMMAND = 0x0112;
    private const int SC_MONITORPOWER = 0xF170;
    private const int PowerOff = 2;
    private const int PowerOn = -1;

    public static void Off(Window window) => Send(window, PowerOff);

    /// <summary>Seit Windows 8 weckt das allein nicht jeden Bildschirm; dazu kommt eine kleine Mausbewegung.</summary>
    public static void On(Window window) => Send(window, PowerOn);

    private static void Send(Window window, int state) =>
        SendMessage(new WindowInteropHelper(window).Handle, WM_SYSCOMMAND, SC_MONITORPOWER, state);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, nint wParam, nint lParam);
}
