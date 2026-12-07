namespace RatioVPN.Core.Dns;

/// <summary>Was die DNS-Umleitung von Windows braucht (für Tests austauschbar).</summary>
public interface IDnsSystem
{
    /// <summary>PID des Dienstes Dnscache oder null, wenn unbekannt.</summary>
    int? DnscachePid();
    /// <summary>Leert den DNS-Zwischenspeicher von Windows.</summary>
    void FlushCache();
    /// <summary>DNS-Suffixe der Netzwerkadapter (z. B. Firmennetz).</summary>
    IReadOnlyCollection<string> AdapterSuffixes();
    /// <summary>DNS-Server von Adaptern ohne Standardroute (z. B. Firmen-VPN): Anfragen an sie bleiben direkt.</summary>
    IReadOnlyCollection<System.Net.IPAddress> DirectDnsServers();
    /// <summary>Zählt Netzwerkwechsel (Adressen geändert); bei Änderung sofort neu einlesen.</summary>
    int NetworkVersion { get; }
}
