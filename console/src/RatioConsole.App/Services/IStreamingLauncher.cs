using System.Threading.Tasks;
using RatioConsole.Core.Streaming;

namespace RatioConsole.App.Services;

/// <summary>Startet Streaming-Kacheln und weiß, ob gerade ein Streaming-Fenster offen ist.</summary>
public interface IStreamingLauncher
{
    /// <summary>Läuft Edge mit einer Streaming-Kachel? Kann aus jedem Thread gefragt werden.</summary>
    bool IsStreaming { get; }

    /// <summary>Muss auf dem UI-Thread gerufen werden; Fehler erscheinen als Meldung.</summary>
    Task LaunchAsync(StreamingTile tile);

    /// <summary>Schließt die Edge-Fenster der Konsole und beendet Edge nach einer Frist, falls es nicht reagiert.</summary>
    Task StopAsync();
}
