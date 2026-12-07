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
}
