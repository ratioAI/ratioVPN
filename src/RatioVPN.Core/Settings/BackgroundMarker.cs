using System.Text.Json;

namespace RatioVPN.Core.Settings;

/// <summary>
/// Inhalt der Markierungsdatei im Maschinenordner: seit wann der Hintergrundmodus eingerichtet ist und wie „Ratio Console
/// erlauben“ davor stand, damit das Entfernen den alten Stand zurückbringt.
/// </summary>
public sealed record BackgroundMarker(DateTime Since, bool ConsoleBridgeBefore)
{
    /// <summary>null ohne Markierung. Eine unlesbare zählt als „vorher aus“: das ist die sichere Seite.</summary>
    public static BackgroundMarker? Read(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            return JsonSerializer.Deserialize<BackgroundMarker>(File.ReadAllText(path)) ?? Unreadable(path);
        }
        catch (JsonException)
        {
            // Frühere Markierungen enthielten nur den Zeitpunkt.
            return Unreadable(path);
        }
    }

    public void Write(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this));

    private static BackgroundMarker Unreadable(string path) => new(File.GetLastWriteTime(path), ConsoleBridgeBefore: false);
}
