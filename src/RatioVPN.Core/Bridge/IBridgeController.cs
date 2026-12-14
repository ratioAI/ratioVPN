using System.Net;
using RatioVPN.Core.WireGuard;

namespace RatioVPN.Core.Bridge;

/// <summary>Eine Verbindung, wie der <see cref="BridgeHost"/> sie für die Wahl des Servers je Land braucht.</summary>
/// <param name="Country">Von Hand gesetztes oder erkanntes Land, "" ohne Land.</param>
/// <param name="CountryConfirmed">Das Land gilt in dieser Sitzung (von Hand gesetzt oder von der IP-Prüfung bestätigt).</param>
/// <param name="Ready">Verbunden und antwortet.</param>
/// <param name="InUse">Eine Programm- oder Fensterregel nutzt die Verbindung.</param>
/// <param name="RecentFailures">Ausfälle der letzten 24 Stunden.</param>
/// <param name="DnsServer">DNS-Server, der durch den Tunnel erreichbar ist, sonst null.</param>
public sealed record BridgeTunnel(
    string Id, string Name, string Country, bool CountryConfirmed, bool Enabled, bool Running, TunnelState State, bool Ready,
    bool InUse, int RecentFailures, string? PublicIp, IPAddress? DnsServer);

/// <summary>
/// Was der <see cref="BridgeHost"/> von Ratio VPN liest und ändert. <see cref="ReadTunnels"/>, <see cref="Connect"/> und
/// das Setzen des Kill-Switch nur im Takt-Thread aufrufen: dort ändern auch Oberfläche und Automatik die Einstellungen.
/// </summary>
public interface IBridgeController : IPortRules
{
    bool BridgeEnabled { get; }

    bool KillSwitch { get; set; }

    IReadOnlyList<BridgeTunnel> ReadTunnels();

    /// <summary>Schaltet die Verbindung ein und startet sie, falls sie nicht läuft.</summary>
    void Connect(string tunnelId);

    /// <summary>Verbindungen, Regeln oder Einstellungen haben sich geändert; kommt aus beliebigen Threads.</summary>
    event Action? Changed;
}
