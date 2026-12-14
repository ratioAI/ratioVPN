namespace RatioConsole.Core.Library;

/// <summary>
/// Ein gestartetes Spiel, bis es endet. Ohne Spielordner zählt bei Programmen der gestartete Prozess, bei URIs ab
/// 5 Sekunden nach dem Start der Prozess des Vordergrundfensters, sobald das nicht mehr Konsole, Shell oder Launcher ist.
/// </summary>
public sealed class LaunchSession
{
    /// <summary>So lange bekommt ein Store-Spiel oder eine Verknüpfung Zeit, ihr Fenster nach vorn zu bringen.</summary>
    public static readonly TimeSpan ForegroundDelay = TimeSpan.FromSeconds(5);

    /// <summary>Shell und Launcher; ihr Fenster ist nach dem Start oft vor dem Spiel vorn, und sie laufen danach weiter.</summary>
    private static readonly HashSet<string> LauncherFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer.exe", "steam.exe", "steamwebhelper.exe", "EpicGamesLauncher.exe", "EpicWebHelper.exe", "EADesktop.exe",
        "upc.exe", "UbisoftConnect.exe", "UplayWebCore.exe", "Battle.net.exe", "GalaxyClient.exe", "RiotClientServices.exe",
        "RiotClientUx.exe", "Riot Client.exe", "Launcher.exe",
    };

    private readonly int _consoleProcessId;
    private readonly IReadOnlyList<string> _directories;
    private readonly GameSessionTracker _tracker;
    private readonly bool _isFollowingForeground;
    private int? _followedProcessId;

    /// <param name="startedProcessId">Prozess aus Process.Start. Zählt nur bei Programmen ohne Spielordner, weil ein
    /// URI oder ein Client wie der von Riot oft nur den Launcher startet, der danach weiterläuft.</param>
    public LaunchSession(GameEntry game, int? startedProcessId, int consoleProcessId, DateTimeOffset launchedAt)
    {
        Game = game;
        LaunchedAt = launchedAt;
        _consoleProcessId = consoleProcessId;
        _directories = game.InstallDirectory is { } folder ? [folder, .. game.TrackedDirectories] : game.TrackedDirectories;
        int? fallback = _directories.Count == 0 && game.Launch.Kind == LaunchKind.Executable ? startedProcessId : null;
        _tracker = new GameSessionTracker(_directories, fallback, launchedAt);
        _isFollowingForeground = _directories.Count == 0 && fallback is null;
    }

    public GameEntry Game { get; }
    public DateTimeOffset LaunchedAt { get; }
    public DateTimeOffset? StartedAt => _tracker.StartedAt;

    public SessionState Update(IReadOnlyList<ProcessInfo> snapshot, int? foregroundProcessId, DateTimeOffset now)
    {
        if (_isFollowingForeground) FollowForeground(snapshot, foregroundProcessId, now);
        return _tracker.Update(snapshot, now, isConsoleInFront: foregroundProcessId == _consoleProcessId);
    }

    /// <summary>
    /// Holt sich die Konsole nach dem Ende den Vordergrund? Nicht, wenn nie ein Spiel lief und ein anderes Programm vorn
    /// ist: ein Launcher, der noch patcht oder auf eine Anmeldung wartet, bleibt dann bedienbar.
    /// </summary>
    public bool ShouldReturnToConsole(int? foregroundProcessId) =>
        StartedAt is not null || foregroundProcessId is null || foregroundProcessId == _consoleProcessId;

    /// <summary>Prozesse, deren Hauptfenster „Spiel beenden“ schließt: alles, was zur Sitzung zählt.</summary>
    public IReadOnlyList<ProcessInfo> ProcessesToClose(IReadOnlyList<ProcessInfo> snapshot) =>
        snapshot.Where(process => process.Id != _consoleProcessId && _tracker.Matches(process)).ToList();

    /// <summary>
    /// Prozesse, die nach der Frist hart beendet werden: nur in den Ordnern des Spiels. Ein Launcher wie steam.exe oder ein
    /// Vordergrundprozess ohne bekannten Ordner wird nie getötet.
    /// </summary>
    public IReadOnlyList<ProcessInfo> ProcessesToKill(IReadOnlyList<ProcessInfo> snapshot) =>
        snapshot
            .Where(process => process.Id != _consoleProcessId && process.Path is { } path &&
                _directories.Any(directory => WindowsPath.IsUnder(path, directory)))
            .ToList();

    /// <summary>Lief nie ein Spielprozess, zählt der Startversuch als „zuletzt gespielt“, aber ohne Spielzeit.</summary>
    public void RecordPlayTime(GameUserData data)
    {
        data.LastPlayed = StartedAt ?? LaunchedAt;
        data.PlaySeconds += (long)_tracker.PlayedDuration.TotalSeconds;
    }

    /// <summary>
    /// Folgt dem Vordergrundprozess. Ist der verfolgte schon weg, darf bis zum Ende der Frist ein neuer folgen: Starter
    /// zeigen kurz ein Fenster und übergeben dann an das eigentliche Spiel.
    /// </summary>
    private void FollowForeground(IReadOnlyList<ProcessInfo> snapshot, int? foregroundProcessId, DateTimeOffset now)
    {
        if (now - LaunchedAt < ForegroundDelay) return;
        if (foregroundProcessId is not { } foreground || foreground == _consoleProcessId || foreground == _followedProcessId) return;
        if (_followedProcessId is { } followed && !CanReplace(followed, snapshot, now)) return;
        if (IsLauncher(snapshot, foreground)) return;

        _followedProcessId = foreground;
        _tracker.Follow(foreground);
    }

    private bool CanReplace(int followedProcessId, IReadOnlyList<ProcessInfo> snapshot, DateTimeOffset now) =>
        (_tracker.State == SessionState.Starting || now - LaunchedAt < GameSessionTracker.LaunchGrace) &&
        snapshot.All(process => process.Id != followedProcessId);

    private static bool IsLauncher(IReadOnlyList<ProcessInfo> snapshot, int processId) =>
        snapshot.FirstOrDefault(process => process.Id == processId)?.Path is { } path &&
        LauncherFileNames.Contains(WindowsPath.GetFileName(path));
}
