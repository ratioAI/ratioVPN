namespace RatioConsole.Core.Library;

/// <summary>Kurze Texte über ein Spiel für die Hauptfläche, z. B. „Steam · 42 h · gestern“.</summary>
public static class GameMeta
{
    public static string SourceName(GameSource source) => source switch
    {
        GameSource.Steam => "Steam",
        GameSource.Epic => "Epic",
        GameSource.Gog => "GOG",
        GameSource.EaApp => "EA app",
        GameSource.Ubisoft => "Ubisoft Connect",
        GameSource.BattleNet => "Battle.net",
        GameSource.Riot => "Riot",
        GameSource.Xbox => "Xbox",
        GameSource.Minecraft => "Minecraft",
        GameSource.Extra => "Programm",
        _ => "Eigener Eintrag",
    };

    public static string Describe(GameSource source, GameUserData data, DateTimeOffset now)
    {
        var parts = new List<string> { SourceName(source) };
        if (FormatPlayTime(data.PlaySeconds) is { } time) parts.Add(time);
        if (data.LastPlayed is { } last) parts.Add(FormatLastPlayed(last, now));
        return string.Join(" · ", parts);
    }

    /// <summary>Unter einer Minute nichts, unter einer Stunde Minuten, sonst volle Stunden.</summary>
    public static string? FormatPlayTime(long seconds)
    {
        if (seconds < 60) return null;
        if (seconds < 3600) return $"{seconds / 60} min";
        return $"{seconds / 3600} h";
    }

    public static string FormatLastPlayed(DateTimeOffset lastPlayed, DateTimeOffset now)
    {
        int days = (now.Date - lastPlayed.ToOffset(now.Offset).Date).Days;
        return days switch
        {
            <= 0 => "heute",
            1 => "gestern",
            < 7 => $"vor {days} Tagen",
            _ when lastPlayed.Year == now.Year => lastPlayed.ToOffset(now.Offset).ToString("dd.MM."),
            _ => lastPlayed.ToOffset(now.Offset).ToString("dd.MM.yyyy"),
        };
    }
}
