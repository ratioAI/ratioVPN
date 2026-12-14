using RatioConsole.Core.Settings;

namespace RatioConsole.Core.Streaming;

public enum StreamingLaunch
{
    /// <summary>Microsoft Edge im App-Modus mit eigenem Profil; dort spielen DRM-Dienste wie Netflix in voller Auflösung.</summary>
    EdgeApp,
    /// <summary>Der eingebaute Browser mit TV-Oberfläche. Er geht nur über Ratio VPN ins Netz.</summary>
    BrowserTv,
}

/// <summary>Eine Kachel der Streaming-Reihe. UseVpn und ImagePath sind die Werte nach den Einstellungen.</summary>
/// <param name="BrandColor">Markenfarbe als „#RRGGBB“; die Kachel zeigt den Namen als Schriftzug darauf.</param>
public sealed record StreamingTile(string Id, string Title, string Url, string BrandColor, StreamingLaunch Launch, bool DefaultVpn)
{
    public bool UseVpn { get; init; } = DefaultVpn;

    /// <summary>Eigenes Bild statt des Schriftzugs; null = Markenfarbe.</summary>
    public string? ImagePath { get; init; }

    /// <summary>Nur Edge kann ohne VPN starten; der eingebaute Browser geht immer über Ratio VPN.</summary>
    public bool CanChooseVpn => Launch == StreamingLaunch.EdgeApp;
}

/// <summary>
/// Die Streaming-Dienste der Konsole. Ohne VPN starten alle außer YouTube, weil viele Dienste VPN-Adressen sperren
/// (Konzept 8.3); jede Kachel lässt sich umstellen und ausblenden.
/// </summary>
public static class StreamingCatalog
{
    public static IReadOnlyList<StreamingTile> Defaults { get; } =
    [
        new("netflix", "Netflix", "https://www.netflix.com", "#E50914", StreamingLaunch.EdgeApp, DefaultVpn: false),
        new("disneyplus", "Disney+", "https://www.disneyplus.com", "#0F2C8C", StreamingLaunch.EdgeApp, DefaultVpn: false),
        new("primevideo", "Prime Video", "https://www.primevideo.com", "#00A8E1", StreamingLaunch.EdgeApp, DefaultVpn: false),
        new("joyn", "Joyn", "https://www.joyn.de", "#26262E", StreamingLaunch.EdgeApp, DefaultVpn: false),
        new("ard", "ARD Mediathek", "https://www.ardmediathek.de", "#003480", StreamingLaunch.EdgeApp, DefaultVpn: false),
        new("zdf", "ZDFmediathek", "https://www.zdf.de", "#FA7D19", StreamingLaunch.EdgeApp, DefaultVpn: false),
        new("youtube", "YouTube", "https://www.youtube.com/tv", "#FF0033", StreamingLaunch.BrowserTv, DefaultVpn: true),
        new("spotify", "Spotify", "https://open.spotify.com", "#1DB954", StreamingLaunch.EdgeApp, DefaultVpn: false),
    ];

    /// <summary>
    /// Sichtbare Kacheln in fester Reihenfolge mit VPN-Wahl und eigenem Bild aus den Einstellungen. Steht in settings.json
    /// null statt einer Liste, zählt das wie keine Einträge.
    /// </summary>
    public static IReadOnlyList<StreamingTile> Tiles(StreamingSettings settings)
    {
        var hidden = settings.HiddenTiles ?? [];
        return Defaults
            .Where(tile => !hidden.Contains(tile.Id))
            .Select(tile => tile with { UseVpn = UsesVpn(settings, tile), ImagePath = ImageFor(settings, tile.Id) })
            .ToList();
    }

    /// <summary>
    /// Speichert nur Abweichungen vom Standard. Für den eingebauten Browser und unbekannte Kacheln gibt es nichts zu wählen.
    /// </summary>
    public static void SetVpn(StreamingSettings settings, string id, bool useVpn)
    {
        if (Find(id) is not { CanChooseVpn: true } tile) return;
        settings.VpnByTile ??= [];
        if (useVpn == tile.DefaultVpn) settings.VpnByTile.Remove(id);
        else settings.VpnByTile[id] = useVpn;
    }

    public static void Hide(StreamingSettings settings, string id)
    {
        if (Find(id) is null) return;
        settings.HiddenTiles ??= [];
        if (!settings.HiddenTiles.Contains(id)) settings.HiddenTiles.Add(id);
    }


    private static StreamingTile? Find(string id) => Defaults.FirstOrDefault(tile => tile.Id == id);

    private static bool UsesVpn(StreamingSettings settings, StreamingTile tile)
    {
        if (!tile.CanChooseVpn) return true;
        return settings.VpnByTile?.TryGetValue(tile.Id, out bool useVpn) == true ? useVpn : tile.DefaultVpn;
    }

    /// <summary>Nur vollständige lokale Pfade: eine Adresse würde die Kachel ins Netz schicken, ein relativer Pfad hinge vom Arbeitsordner ab.</summary>
    private static string? ImageFor(StreamingSettings settings, string id) =>
        settings.ImageByTile?.TryGetValue(id, out var path) == true && !string.IsNullOrEmpty(path) && Path.IsPathFullyQualified(path)
            ? path
            : null;
}
