namespace RatioConsole.Core.Watchdog;

/// <summary>
/// Zählt Starts der Konsole, die nichts bringen: Sie startet gar nicht oder endet in den ersten Sekunden wieder. Nach
/// einigen davon in Folge greift eine Notlösung; ein längerer Lauf setzt die Zählung zurück.
/// </summary>
public sealed class StartFailureCounter
{
    public const int MaxFailures = 3;
    public static readonly TimeSpan QuickExitLimit = TimeSpan.FromSeconds(10);

    private int _failures;

    /// <returns>true genau beim Erreichen der Schwelle, damit die Notlösung nur einmal greift.</returns>
    public bool RecordFailedStart() => ++_failures == MaxFailures;

    /// <returns>true genau beim Erreichen der Schwelle.</returns>
    public bool RecordExit(TimeSpan runtime)
    {
        if (runtime < QuickExitLimit) return RecordFailedStart();
        _failures = 0;
        return false;
    }

    /// <summary>Nach einer Notlösung, die die Konsole wieder startfähig machen soll, beginnt die Zählung neu.</summary>
    public void Reset() => _failures = 0;
}
