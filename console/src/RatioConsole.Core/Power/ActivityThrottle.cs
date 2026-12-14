namespace RatioConsole.Core.Power;

/// <summary>
/// Windows zählt Controller-Eingaben nicht als Aktivität, deshalb meldet die Konsole sie selbst. Eine Meldung pro
/// Intervall genügt, weil jede die Leerlaufzähler von Windows ganz zurücksetzt und diese mindestens eine Minute laufen.
/// </summary>
public sealed class ActivityThrottle
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    private DateTimeOffset? _lastReport;

    /// <summary>true, wenn diese Eingabe an Windows gehen soll; nach einer zurückgestellten Uhr sofort.</summary>
    public bool ShouldReport(DateTimeOffset now)
    {
        if (_lastReport is { } last && now >= last && now - last < Interval) return false;
        _lastReport = now;
        return true;
    }
}
