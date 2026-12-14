namespace RatioConsole.Core.Library;

/// <summary>Ein laufender Prozess, wie die App ihn sieht; Path ist null, wenn Windows ihn nicht verrät.</summary>
public sealed record ProcessInfo(int Id, string? Path, DateTimeOffset? StartTime);

public enum SessionState
{
    /// <summary>Gestartet, aber noch kein passender Prozess gesehen.</summary>
    Starting,
    Running,
    Ended,
}

/// <summary>
/// Erkennt aus regelmäßigen Prozesslisten, ob ein gestartetes Spiel läuft und wann es endet. Launcher, Anti-Cheat-Starter
/// und Spiele, die sich selbst neu starten, lassen kurze Lücken; die Fristen sorgen dafür, dass die Sitzung daran nicht endet.
/// </summary>
public sealed class GameSessionTracker
{
    /// <summary>So lange nach dem Start darf es dauern, bis das Spiel wirklich läuft (Launcher-Umwege, Updates).</summary>
    public static readonly TimeSpan LaunchGrace = TimeSpan.FromSeconds(60);

    /// <summary>So lange darf das Spiel danach verschwunden sein, ohne dass die Sitzung endet.</summary>
    public static readonly TimeSpan EndAfterGap = TimeSpan.FromSeconds(5);

    private readonly string? _installDirectory;
    private readonly int? _fallbackProcessId;
    private readonly DateTimeOffset _launchedAt;
    private DateTimeOffset? _fallbackStartTime;
    private DateTimeOffset _lastSeen;

    /// <param name="installDirectory">Spielordner; jeder Prozess darunter zählt als Spiel.</param>
    /// <param name="fallbackProcessId">Prozess, der ohne bekannten Ordner verfolgt wird (Store-Apps, Verknüpfungen).</param>
    public GameSessionTracker(string? installDirectory, int? fallbackProcessId, DateTimeOffset launchedAt)
    {
        _installDirectory = installDirectory;
        _fallbackProcessId = fallbackProcessId;
        _launchedAt = launchedAt;
    }

    public SessionState State { get; private set; } = SessionState.Starting;

    /// <summary>Wann zum ersten Mal ein Spielprozess lief; null, wenn nie.</summary>
    public DateTimeOffset? StartedAt { get; private set; }

    /// <summary>Wann zuletzt ein Spielprozess lief, oder wann aufgegeben wurde, falls nie einer lief.</summary>
    public DateTimeOffset? EndedAt { get; private set; }

    public TimeSpan PlayedDuration => StartedAt is { } started ? (EndedAt ?? _lastSeen) - started : TimeSpan.Zero;

    public bool Matches(ProcessInfo process)
    {
        if (_installDirectory is not null && process.Path is not null && WindowsPath.IsUnder(process.Path, _installDirectory))
            return true;
        return IsFallbackProcess(process);
    }

    public SessionState Update(IReadOnlyList<ProcessInfo> snapshot, DateTimeOffset now)
    {
        if (State == SessionState.Ended) return State;
        if (ContainsGame(snapshot))
        {
            StartedAt ??= now;
            _lastSeen = now;
            State = SessionState.Running;
            return State;
        }
        if (now - _launchedAt < LaunchGrace) return State;

        if (State == SessionState.Starting)
            End(now);
        else if (now - _lastSeen >= EndAfterGap)
            End(_lastSeen);
        return State;
    }

    private bool ContainsGame(IReadOnlyList<ProcessInfo> snapshot)
    {
        bool found = false;
        foreach (var process in snapshot.Where(Matches))
        {
            // Die Startzeit des Ersatzprozesses merken, damit eine später wiederverwendete Prozess-ID nicht mitzählt.
            if (process.Id == _fallbackProcessId) _fallbackStartTime ??= process.StartTime;
            found = true;
        }
        return found;
    }

    private bool IsFallbackProcess(ProcessInfo process) =>
        process.Id == _fallbackProcessId &&
        (_fallbackStartTime is null || process.StartTime is null || process.StartTime == _fallbackStartTime);

    private void End(DateTimeOffset endedAt)
    {
        EndedAt = endedAt;
        State = SessionState.Ended;
    }
}
