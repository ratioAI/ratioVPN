namespace RatioConsole.Core.Watchdog;

/// <summary>
/// Wie lange der Wächter nach dem Ende der Konsole wartet. Normal startet er sie sofort wieder; stürzt sie in kurzer
/// Zeit immer wieder ab, wartet er länger, damit eine kaputte Version den PC nicht mit Neustarts auslastet.
/// </summary>
public sealed class RestartPolicy
{
    public const int MaxQuickExits = 5;
    public static readonly TimeSpan NormalDelay = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan BackoffDelay = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(2);

    private readonly Queue<DateTimeOffset> _exits = new();

    public void RecordExit(DateTimeOffset now)
    {
        _exits.Enqueue(now);
        Forget(now);
    }

    public TimeSpan NextDelay(DateTimeOffset now)
    {
        Forget(now);
        return _exits.Count > MaxQuickExits ? BackoffDelay : NormalDelay;
    }

    private void Forget(DateTimeOffset now)
    {
        while (_exits.Count > 0 && now - _exits.Peek() > Window) _exits.Dequeue();
    }
}
