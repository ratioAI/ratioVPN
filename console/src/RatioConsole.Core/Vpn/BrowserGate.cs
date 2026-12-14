namespace RatioConsole.Core.Vpn;

/// <summary>Ob der Browser Seiten zeigen darf, über welchen Proxy, und sonst warum nicht.</summary>
public sealed record GateState(bool IsOpen, int? ProxyPort, string Reason);

/// <summary>
/// Sperre des Browsers. Offen nur mit frischem Status „verbunden“ für das gewählte Land und einem zugeteilten Proxy,
/// der einen bereiten Server hat; alles andere sperrt sofort. Die Zeit kommt von außen, damit sich das Verhalten ohne
/// Warten prüfen lässt.
/// </summary>
public sealed class BrowserGate
{
    /// <summary>Status wird jede Sekunde abgefragt; bleibt er doppelt so lange aus, gilt die Verbindung als weg.</summary>
    public static readonly TimeSpan MaxStatusAge = TimeSpan.FromSeconds(2);

    public const string ReasonNotRunning = "Ratio VPN läuft nicht";
    public const string ReasonNotAllowed = "Ratio Console ist in Ratio VPN nicht erlaubt";
    public const string ReasonInterrupted = "Verbindung unterbrochen";
    public const string ReasonConnecting = "Verbinde …";

    private bool _isPipeConnected;
    private bool _isDisabled;
    private bool _hasNoServer;
    private VpnState? _status;
    private DateTimeOffset? _statusRequestedAt;
    private DateTimeOffset? _downAt;
    private int? _leasePort;
    private DateTimeOffset _leaseGrantedAt;
    private bool _hasLeaseServer;
    private DateTimeOffset _now = DateTimeOffset.MinValue;

    public BrowserGate(string country) => Country = country;

    public string Country { get; private set; }

    public GateState State => Evaluate();

    /// <summary>Wird auch false, wenn ein Status zeigt, dass Ratio VPN den zugeteilten Proxy geschlossen hat.</summary>
    public bool HasLease => _leasePort is not null;

    public static string ReasonNoServer(string country) => $"Kein Server für {country}";

    public void PipeConnected(DateTimeOffset now)
    {
        Advance(now);
        _isPipeConnected = true;
        _isDisabled = false;
        _hasNoServer = false;
        ForgetStatus();
    }

    /// <summary>Ratio VPN gibt die Proxys einer getrennten Sitzung frei, deshalb fällt auch die Zuteilung weg.</summary>
    public void PipeLost(DateTimeOffset now)
    {
        Advance(now);
        _isPipeConnected = false;
        _leasePort = null;
        ForgetStatus();
    }

    /// <param name="requestedAt">Wann die Statusanfrage losging; eine Antwort von vor dem letzten Abbruch zählt nicht.</param>
    /// <param name="proxies">Offene Proxys laut Status; fehlt der zugeteilte darin, hat Ratio VPN ihn geschlossen.</param>
    public void Status(VpnSnapshot snapshot, DateTimeOffset requestedAt, IReadOnlyList<BridgeProxy>? proxies = null)
    {
        if (!string.Equals(snapshot.Country, Country, StringComparison.OrdinalIgnoreCase)) return;
        if (_downAt is { } down && requestedAt <= down) return;
        Advance(requestedAt);
        _isDisabled = false;
        _hasNoServer = snapshot.Problem == BridgeErrors.NoServer;
        _status = snapshot.State;
        if (_statusRequestedAt is null || requestedAt > _statusRequestedAt) _statusRequestedAt = requestedAt;
        if (proxies is not null && !IsLeaseListed(proxies, requestedAt)) _leasePort = null;
    }

    /// <summary>Nur „down“ sperrt; „up“ öffnet nicht allein, das tut erst der nächste Status.</summary>
    public void Event(BridgeEventKind kind, DateTimeOffset now)
    {
        Advance(now);
        if (kind != BridgeEventKind.Down) return;
        _status = VpnState.Down;
        _downAt = now;
    }

    /// <param name="grantedAt">Wann die Zuteilung ankam; erst ein Status, der danach angefragt wurde, kennt den Proxy.</param>
    /// <param name="hasServer">Ohne bereiten Server lehnt der Proxy jede Verbindung ab; dann öffnet erst ein solcher Status.</param>
    public void LeaseGranted(int port, DateTimeOffset grantedAt, bool hasServer)
    {
        Advance(grantedAt);
        _leasePort = port;
        _leaseGrantedAt = grantedAt;
        _hasLeaseServer = hasServer;
    }

    public void LeaseLost() => _leasePort = null;

    /// <summary>„disabled“ schließt in Ratio VPN alle Proxys; „no-server“ gilt bis zum nächsten Status mit Server.</summary>
    public void Error(string error)
    {
        switch (error)
        {
            case BridgeErrors.Disabled:
                _isDisabled = true;
                _leasePort = null;
                break;
            case BridgeErrors.NoServer:
                _hasNoServer = true;
                break;
        }
    }

    public void Tick(DateTimeOffset now) => Advance(now);

    /// <summary>Ein anderes Land braucht einen eigenen Proxy und einen eigenen Status.</summary>
    public void SelectCountry(string country)
    {
        Country = country;
        _leasePort = null;
        _hasNoServer = false;
        ForgetStatus();
    }

    private void ForgetStatus()
    {
        _status = null;
        _statusRequestedAt = null;
        _downAt = null;
    }

    /// <summary>Ein Status, der vor dem Ende der Zuteilung angefragt wurde, kann den neuen Proxy noch nicht kennen.</summary>
    private bool IsLeaseListed(IReadOnlyList<BridgeProxy> proxies, DateTimeOffset requestedAt) =>
        _leasePort is not { } port
        || requestedAt <= _leaseGrantedAt
        || proxies.Any(p => p.Port == port && string.Equals(p.Country, Country, StringComparison.OrdinalIgnoreCase));

    /// <summary>Ohne Server bei der Zuteilung sagt erst ein späterer Status, ob der Proxy jetzt einen hat.</summary>
    private bool IsLeaseReady(DateTimeOffset statusAt) => _hasLeaseServer || statusAt > _leaseGrantedAt;

    private void Advance(DateTimeOffset now)
    {
        if (now > _now) _now = now;
    }

    private GateState Evaluate()
    {
        if (!_isPipeConnected) return Locked(ReasonNotRunning);
        if (_isDisabled) return Locked(ReasonNotAllowed);
        if (_hasNoServer) return Locked(ReasonNoServer(Country));
        if (_status is not { } status || _statusRequestedAt is not { } statusAt) return Locked(ReasonConnecting);
        if (_now - statusAt > MaxStatusAge) return Locked(ReasonInterrupted);
        return status switch
        {
            VpnState.Connected when _leasePort is { } port && IsLeaseReady(statusAt) => new GateState(true, port, ""),
            VpnState.Connected or VpnState.Connecting or VpnState.Unknown => Locked(ReasonConnecting),
            _ => Locked(ReasonInterrupted),
        };
    }

    private GateState Locked(string reason) => new(false, _leasePort, reason);
}
