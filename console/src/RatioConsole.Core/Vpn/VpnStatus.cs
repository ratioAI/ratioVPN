namespace RatioConsole.Core.Vpn;

public enum VpnState
{
    /// <summary>Noch keine Antwort von Ratio VPN.</summary>
    Unknown,
    /// <summary>Ratio VPN läuft nicht oder ist nicht installiert.</summary>
    Unavailable,
    /// <summary>Ratio VPN läuft, aber „Ratio Console erlauben“ ist aus.</summary>
    Disabled,
    Connecting,
    Connected,
    /// <summary>Kein Server des gewählten Landes ist verbunden.</summary>
    Down,
}

/// <summary>Zustand der Verbindung für das gewählte Land, wie die obere Leiste und der Browser ihn brauchen.</summary>
/// <param name="Problem">Fehlercode von Ratio VPN zu diesem Zustand, z. B. „no-server“ (<see cref="BridgeErrors"/>).</param>
public sealed record VpnSnapshot(VpnState State, string Country, string? PublicIp = null, string? TunnelName = null, string? Problem = null)
{
    public static VpnSnapshot Initial(string country) => new(VpnState.Unknown, country);

    public bool IsConnected => State == VpnState.Connected;
}

public interface IVpnStatus
{
    VpnSnapshot Current { get; }

    /// <summary>Kann aus einem Hintergrund-Thread kommen.</summary>
    event Action? Changed;
}

public sealed record VpnConnection(string Id, string Name, string Country, string State, string? PublicIp);

/// <summary>Ein geöffneter Proxy von Ratio VPN für ein Land.</summary>
public sealed record ProxyLease(int Port, string Country, string? TunnelName, string? PublicIp);

/// <summary>Steuerung von Ratio VPN über die Pipe, so weit Ratio Console sie braucht.</summary>
public interface IVpnBridge : IVpnStatus
{
    IReadOnlyList<VpnConnection> Connections { get; }
    bool KillSwitch { get; }

    Task<ProxyLease> AssignAsync(string country, CancellationToken cancellationToken = default);
    Task ReleaseAsync(int port, CancellationToken cancellationToken = default);
    Task ConnectAsync(string country, CancellationToken cancellationToken = default);
    Task SetKillSwitchAsync(bool on, CancellationToken cancellationToken = default);
    /// <summary>Wählt das Land für Browser und obere Leiste und speichert es.</summary>
    Task SelectCountryAsync(string country, CancellationToken cancellationToken = default);

    /// <summary>Jede Nachricht für die Browser-Sperre, auch ohne Änderung. Kann aus einem Hintergrund-Thread kommen.</summary>
    event Action<VpnSignal>? Signal;
}
