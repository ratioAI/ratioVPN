using System.Security.Cryptography;
using System.Text;

namespace RatioConsole.Core.Phone;

/// <summary>
/// Sechsstelliger Einmal-Code für die Kopplung mit dem Handy, 10 Minuten gültig. Nach zu vielen falschen
/// Versuchen verfällt er, damit niemand im Heimnetz alle Codes durchprobieren kann.
/// </summary>
public sealed class PairingCode
{
    public const int Digits = 6;
    public const int MaxFailedAttempts = 10;
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    private const int CodeSpace = 1_000_000;

    private readonly Func<DateTimeOffset> _clock;
    private readonly object _lock = new();
    private string? _code;
    private DateTimeOffset _expires;
    private int _failedAttempts;

    public PairingCode(Func<DateTimeOffset>? clock = null) => _clock = clock ?? (() => DateTimeOffset.UtcNow);

    /// <summary>Der gültige Code oder null, wenn keiner aussteht.</summary>
    public string? Current
    {
        get
        {
            lock (_lock) return IsActive() ? _code : null;
        }
    }

    /// <summary>Erzeugt einen neuen Code; ein älterer wird damit ungültig.</summary>
    public string Renew()
    {
        string code = RandomNumberGenerator.GetInt32(CodeSpace).ToString("D" + Digits);
        lock (_lock)
        {
            _code = code;
            _expires = _clock() + Lifetime;
            _failedAttempts = 0;
        }
        return code;
    }

    /// <summary>Der Code steht groß auf dem Fernseher; nach dem Schließen des Blatts darf ihn niemand mehr einlösen.</summary>
    public void Revoke()
    {
        lock (_lock) _code = null;
    }

    /// <summary>Löst den Code ein; danach ist er verbraucht.</summary>
    public bool TryRedeem(string? candidate)
    {
        lock (_lock)
        {
            if (!IsActive() || candidate is null) return false;
            bool matches = CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(candidate), Encoding.ASCII.GetBytes(_code!));
            if (matches)
            {
                _code = null;
                return true;
            }
            if (++_failedAttempts >= MaxFailedAttempts) _code = null;
            return false;
        }
    }

    private bool IsActive() => _code is not null && _clock() < _expires;
}
