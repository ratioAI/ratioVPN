using System.Globalization;
using System.Text;

namespace RatioConsole.Core.Audio;

/// <summary>
/// Die Datei, die Equalizer APO per „Include: ratio-console.txt“ einbindet. Sie enthält nur die Verzögerung für
/// Lippensynchronität; Equalizer APO bemerkt Änderungen selbst und lädt sie nach.
/// </summary>
public static class EqualizerApoFile
{
    public const string FileName = "ratio-console.txt";
    public const int MinDelayMs = 0;
    public const int MaxDelayMs = 2000;

    public static string Render(int delayMs)
    {
        int clamped = Math.Clamp(delayMs, MinDelayMs, MaxDelayMs);
        return $"Delay: {clamped.ToString(CultureInfo.InvariantCulture)} ms\r\n";
    }

    /// <summary>
    /// Überschreibt die vorhandene Datei an Ort und Stelle und legt keine an. Das Setup gibt dem Konto „Konsole“ kein
    /// Schreibrecht, weil Equalizer APO jede Zeile darin im Audiodienst ausführt; gelingen kann das also nur, wenn der
    /// Config-Ordner von Equalizer APO selbst für alle beschreibbar ist.
    /// </summary>
    /// <exception cref="IOException">Datei fehlt (Equalizer APO nicht eingerichtet) oder ist gesperrt.</exception>
    /// <exception cref="UnauthorizedAccessException">Kein Schreibrecht auf die Datei.</exception>
    public static void Write(string path, int delayMs)
    {
        var bytes = Encoding.ASCII.GetBytes(Render(delayMs));
        using var stream = new FileStream(path, FileMode.Truncate, FileAccess.Write, FileShare.Read);
        stream.Write(bytes);
    }
}
