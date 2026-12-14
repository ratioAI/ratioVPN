namespace RatioConsole.Core.Library;

/// <summary>Laufzeit des aktuellen Spiels für das Overlay, z. B. „seit 1:23 h“.</summary>
public static class RunningTime
{
    public static string Describe(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.FromMinutes(1)) return "gerade gestartet";
        if (elapsed < TimeSpan.FromHours(1)) return $"seit {(int)elapsed.TotalMinutes} min";
        return $"seit {(int)elapsed.TotalHours}:{elapsed.Minutes:00} h";
    }
}
