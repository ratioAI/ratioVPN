namespace RatioConsole.Core.Library;

/// <summary>Findet Cover für die Bibliothek; umgesetzt von <see cref="CoverResolver"/>, in Tests durch feste Pfade ersetzt.</summary>
public interface ICoverSource
{
    /// <summary>Nur lokale Quellen, ohne Netz; schnell genug, um es für jedes Spiel beim Scan zu fragen.</summary>
    string? FindLocal(GameEntry game, GameUserData data);

    /// <summary>Lokal oder aus dem Netz; null, wenn es kein Cover gibt oder das Netz gerade nicht hilft.</summary>
    Task<string?> ResolveAsync(GameEntry game, GameUserData data, CancellationToken cancellationToken);
}
