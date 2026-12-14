using System;
using System.Runtime.InteropServices;

namespace RatioConsole.App.Windows;

/// <summary>Zeit seit der letzten Maus- oder Tastatureingabe in dieser Sitzung (Controller zählt Windows nicht mit).</summary>
public static class SystemIdle
{
    public static TimeSpan SinceLastInput()
    {
        var info = new LASTINPUTINFO { Size = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info)) return TimeSpan.Zero;
        // Beide Zähler laufen nach 49,7 Tagen über; die Differenz ohne Vorzeichen bleibt trotzdem richtig.
        uint elapsedMs = unchecked((uint)Environment.TickCount - info.Time);
        return TimeSpan.FromMilliseconds(elapsedMs);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint Size;
        public uint Time;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);
}
