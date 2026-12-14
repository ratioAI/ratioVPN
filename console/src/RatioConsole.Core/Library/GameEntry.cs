namespace RatioConsole.Core.Library;

public enum GameSource
{
    Steam,
    Epic,
    Gog,
    EaApp,
    Ubisoft,
    BattleNet,
    Riot,
    Xbox,
    Minecraft,
    /// <summary>Moonlight, mpv, Jellyfin und andere feste Programme.</summary>
    Extra,
    Manual,
}

public enum LaunchKind
{
    /// <summary>Wird über die Shell geöffnet (steam://…, shell:AppsFolder\…).</summary>
    Uri,
    Executable,
}

/// <summary>Wie ein Eintrag gestartet wird. Argumente sind eine Liste, nie ein zusammengesetzter Shell-String.</summary>
public sealed record LaunchTarget(LaunchKind Kind, string Target, IReadOnlyList<string> Arguments, string? WorkingDirectory)
{
    public static LaunchTarget ForUri(string uri) => new(LaunchKind.Uri, uri, [], null);

    public static LaunchTarget ForExecutable(string path, IReadOnlyList<string>? arguments = null, string? workingDirectory = null) =>
        new(LaunchKind.Executable, path, arguments ?? [], workingDirectory ?? System.IO.Path.GetDirectoryName(path));

    /// <summary>Store-App über ihre AUMID (Paketfamilie!App-ID).</summary>
    public static LaunchTarget ForPackagedApp(string appUserModelId) => ForUri($"shell:AppsFolder\\{appUserModelId}");
}

/// <summary>Ein Spiel oder Programm in der Bibliothek, so wie ein Scanner es findet.</summary>
public sealed record GameEntry
{
    /// <summary>„quelle:schlüssel“, über Scans hinweg gleich (z. B. steam:570).</summary>
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required GameSource Source { get; init; }
    public required LaunchTarget Launch { get; init; }
    /// <summary>Ordner, in dem die Programmdateien des Spiels liegen; daran erkennt die Konsole laufende Spielprozesse.</summary>
    public string? InstallDirectory { get; init; }
    /// <summary>Weitere Ordner, die nur diesem Spiel gehören, etwa die Java-Laufzeit von Minecraft; ihre Prozesse zählen mit.</summary>
    public IReadOnlyList<string> TrackedDirectories { get; init; } = [];
    public string? SteamAppId { get; init; }
    /// <summary>Cover, das der Scanner selbst gefunden hat (z. B. aus dem Launcher-Cache).</summary>
    public string? CoverPath { get; init; }

    public static string MakeId(GameSource source, string key) =>
        $"{source.ToString().ToLowerInvariant()}:{key.ToLowerInvariant()}";
}

/// <summary>Was der Nutzer zu einem Spiel festgelegt hat und was die Konsole mitzählt (library.json).</summary>
public sealed class GameUserData
{
    public bool Favorite { get; set; }
    public bool Party { get; set; }
    public bool Hidden { get; set; }
    public string? CustomCover { get; set; }
    public DateTimeOffset? LastPlayed { get; set; }
    public long PlaySeconds { get; set; }
}
