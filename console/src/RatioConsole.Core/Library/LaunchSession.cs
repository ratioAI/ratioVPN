namespace RatioConsole.Core.Library;

/// <summary>
/// Ein gestartetes Spiel, bis es endet. Ohne Spielordner zählt bei Programmen der gestartete Prozess, bei URIs ab
/// 5 Sekunden nach dem Start der Prozess des Vordergrundfensters, sobald das nicht mehr die Konsole ist.
/// </summary>
public sealed class LaunchSession
{
    /// <summary>So lange bekommt ein Store-Spiel oder eine Verknüpfung Zeit, ihr Fenster nach vorn zu bringen.</summary>
    public static readonly TimeSpan ForegroundDelay = TimeSpan.FromSeconds(5);

    private readonly int _consoleProcessId;
    private GameSessionTracker _tracker;
    private bool _isWaitingForForeground;

    /// <param name="startedProcessId">Prozess aus Process.Start. Zählt nur bei Programmen ohne Spielordner, weil ein
    /// URI oder ein Client wie der von Riot oft nur den Launcher startet, der danach weiterläuft.</param>
    public LaunchSession(GameEntry game, int? startedProcessId, int consoleProcessId, DateTimeOffset launchedAt)
    {
        Game = game;
        LaunchedAt = launchedAt;
        _consoleProcessId = consoleProcessId;
        int? fallback = game.InstallDirectory is null && game.Launch.Kind == LaunchKind.Executable ? startedProcessId : null;
        _tracker = new GameSessionTracker(game.InstallDirectory, fallback, launchedAt);
        _isWaitingForForeground = game.InstallDirectory is null && fallback is null;
    }

    public GameEntry Game { get; }
    public DateTimeOffset LaunchedAt { get; }
    public DateTimeOffset? StartedAt => _tracker.StartedAt;

    public SessionState Update(IReadOnlyList<ProcessInfo> snapshot, int? foregroundProcessId, DateTimeOffset now)
    {
        if (_isWaitingForForeground && now - LaunchedAt >= ForegroundDelay &&
            foregroundProcessId is { } foreground && foreground != _consoleProcessId)
        {
            _tracker = new GameSessionTracker(null, foreground, LaunchedAt);
            _isWaitingForForeground = false;
        }
        return _tracker.Update(snapshot, now);
    }

    /// <summary>Prozesse, deren Hauptfenster „Spiel beenden“ schließt: alles, was zur Sitzung zählt.</summary>
    public IReadOnlyList<ProcessInfo> ProcessesToClose(IReadOnlyList<ProcessInfo> snapshot) =>
        snapshot.Where(process => process.Id != _consoleProcessId && _tracker.Matches(process)).ToList();

    /// <summary>
    /// Prozesse, die nach der Frist hart beendet werden: nur im Spielordner. Ein Launcher wie steam.exe oder ein
    /// Vordergrundprozess ohne bekannten Ordner wird nie getötet.
    /// </summary>
    public IReadOnlyList<ProcessInfo> ProcessesToKill(IReadOnlyList<ProcessInfo> snapshot)
    {
        if (Game.InstallDirectory is not { } folder) return [];
        return snapshot
            .Where(process => process.Id != _consoleProcessId && process.Path is not null && WindowsPath.IsUnder(process.Path, folder))
            .ToList();
    }

    /// <summary>Lief nie ein Spielprozess, zählt der Startversuch als „zuletzt gespielt“, aber ohne Spielzeit.</summary>
    public void RecordPlayTime(GameUserData data)
    {
        data.LastPlayed = StartedAt ?? LaunchedAt;
        data.PlaySeconds += (long)_tracker.PlayedDuration.TotalSeconds;
    }
}
