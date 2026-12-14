using System;
using System.Runtime.InteropServices;

namespace RatioConsole.App.Windows;

/// <summary>
/// Leerlauf aus Sicht von Windows. Windows zählt nur Maus und Tastatur, keine Controller; die Konsole meldet deren
/// Eingaben deshalb selbst.
/// </summary>
public static class SystemIdle
{
    private const uint ES_SYSTEM_REQUIRED = 0x00000001;
    private const uint ES_DISPLAY_REQUIRED = 0x00000002;

    /// <summary>Zeit seit der letzten Maus- oder Tastatureingabe in dieser Sitzung.</summary>
    public static TimeSpan SinceLastInput()
    {
        var info = new LASTINPUTINFO { Size = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info)) return TimeSpan.Zero;
        // Beide Zähler laufen nach 49,7 Tagen über; die Differenz ohne Vorzeichen bleibt trotzdem richtig.
        uint elapsedMs = unchecked((uint)Environment.TickCount - info.Time);
        return TimeSpan.FromMilliseconds(elapsedMs);
    }

    /// <summary>
    /// Setzt die Zähler für Ruhezustand und Bildschirm aus einmal zurück; ohne ES_CONTINUOUS bleibt keine Sperre stehen.
    /// Einen Bildschirm, den Windows selbst abgeschaltet hat, schaltet das wieder an.
    /// </summary>
    /// <returns>false, wenn Windows den Aufruf abgelehnt hat.</returns>
    public static bool ReportActivity() => SetThreadExecutionState(ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED) != 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint Size;
        public uint Time;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);
}
