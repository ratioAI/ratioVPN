namespace RatioConsole.Core.Input;

/// <summary>
/// Wiederholt eine gehaltene Richtung wie eine Tastatur: erst nach einer Pause, dann gleichmäßig und
/// nach einigen Schritten schneller. Jeder Controller hat seinen eigenen, damit zwei Spieler sich nicht stören.
/// </summary>
public sealed class DirectionRepeater
{
    public const int InitialDelayMs = 380;
    public const int RepeatIntervalMs = 90;
    public const int FastIntervalMs = 50;
    public const int RepeatsBeforeFast = 8;

    private UiAction? _held;
    private long _nextRepeatAt;
    private int _repeats;

    public UiAction? Held => _held;

    /// <summary>Neue Richtung gedrückt: sie zählt sofort einmal und startet die Wiederholung neu.</summary>
    public UiAction Press(UiAction direction, long nowMs)
    {
        _held = direction;
        _nextRepeatAt = nowMs + InitialDelayMs;
        _repeats = 0;
        return direction;
    }

    /// <summary>Loslassen einer anderen Richtung als der gehaltenen ändert nichts.</summary>
    public void Release(UiAction direction)
    {
        if (_held == direction) _held = null;
    }

    public void ReleaseAll() => _held = null;

    /// <summary>Höchstens eine Wiederholung pro Aufruf, damit ein verspäteter Takt keine Serie auslöst.</summary>
    public UiAction? Tick(long nowMs)
    {
        if (_held is not { } held || nowMs < _nextRepeatAt) return null;
        _repeats++;
        int interval = _repeats >= RepeatsBeforeFast ? FastIntervalMs : RepeatIntervalMs;
        _nextRepeatAt = nowMs + interval;
        return held;
    }
}
