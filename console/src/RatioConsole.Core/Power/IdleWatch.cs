using RatioConsole.Core.Settings;

namespace RatioConsole.Core.Power;

/// <summary>
/// Entscheidet, wann der Bildschirm ausgeht: nach <see cref="PowerSettings.IdleMinutes"/> ohne Eingabe im Menü.
/// Solange ein Spiel läuft, gestreamt wird oder ein anderes Fenster vorn ist, zählt das als Aktivität, damit der
/// Bildschirm nach dem Spiel nicht sofort schwarz wird.
/// </summary>
public sealed class IdleWatch
{
    private readonly PowerSettings _settings;
    private DateTimeOffset _lastActivity;

    public IdleWatch(PowerSettings settings, DateTimeOffset start)
    {
        _settings = settings;
        _lastActivity = start;
    }

    /// <summary>Eingabe zum angegebenen Zeitpunkt; ältere Zeitpunkte als der letzte bekannte ändern nichts.</summary>
    public void Touch(DateTimeOffset at)
    {
        if (at > _lastActivity) _lastActivity = at;
    }

    public bool ShouldBlank(DateTimeOffset now, bool isGameRunning, bool isStreaming, bool isConsoleInFront)
    {
        if (_settings.IdleMinutes <= 0) return false;
        if (isGameRunning || isStreaming || !isConsoleInFront)
        {
            Touch(now);
            return false;
        }
        return now - _lastActivity >= TimeSpan.FromMinutes(_settings.IdleMinutes);
    }
}
