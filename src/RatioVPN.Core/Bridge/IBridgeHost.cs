using System.Net;

namespace RatioVPN.Core.Bridge;

public enum BridgeConnectionState { Connected, Connecting, Down, Off }

/// <summary>Eine Verbindung, wie Ratio Console sie sieht.</summary>
/// <param name="Country">Land (zweistelliger Code, von Hand gesetzt oder erkannt) oder "" ohne Land. Der Proxy nimmt nur Server, deren
/// Land in dieser Sitzung bestätigt ist (<see cref="IBridgeHost.CurrentTunnelFor"/>).</param>
/// <param name="DnsServer">DNS-Server des Tunnels für den Proxy; null, wenn keiner durch den Tunnel erreichbar ist.</param>
public sealed record BridgeConnectionInfo(
    string Id, string Name, string Country, BridgeConnectionState State, string? PublicIp, IPAddress? DnsServer);

/// <summary>
/// Was die Anbindung von Ratio Console von Ratio VPN braucht (umgesetzt in der App auf Basis von VpnController und der
/// Länderwahl). Alle Mitglieder werden aus beliebigen Threads aufgerufen.
/// </summary>
public interface IBridgeHost : IPortRules
{
    /// <summary>„Ratio Console erlauben“ ist eingeschaltet.</summary>
    bool IsEnabled { get; }

    IReadOnlyList<BridgeConnectionInfo> Connections { get; }

    bool KillSwitch { get; }

    /// <summary>Verbindet einen Server des Landes; false, wenn das Land keinen hat.</summary>
    Task<bool> ConnectCountryAsync(string country);

    /// <summary>Verbundener Server, den neue Proxy-Verbindungen des Landes nehmen; null, wenn keiner bereit ist.</summary>
    string? CurrentTunnelFor(string country);

    Task SetKillSwitchAsync(bool on);

    /// <summary>Verbindungen, Länder, IPs, Kill-Switch oder <see cref="IsEnabled"/> haben sich geändert.</summary>
    event Action? Changed;
}
