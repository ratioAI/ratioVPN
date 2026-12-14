namespace RatioConsole.Core.Settings;

/// <summary>Schlüssel für Fremddienste (secrets.json neben settings.json). Diese Datei gehört nie ins Repo.</summary>
public sealed class ConsoleSecrets
{
    public string? SteamGridDbKey { get; set; }
}
