using System.Runtime.InteropServices;

namespace RatioConsole.Watchdog;

/// <summary>Zustand der Windows-Sitzung, in der der Wächter als Shell läuft.</summary>
internal static class Session
{
    private const int SM_SHUTTINGDOWN = 0x2000;

    /// <summary>
    /// Beim Abmelden und Herunterfahren schließt Windows auch die Konsole; ein Neustart in diesem Moment würde das
    /// Abmelden aufhalten.
    /// </summary>
    public static bool IsEnding => GetSystemMetrics(SM_SHUTTINGDOWN) != 0;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
}
