namespace RatioVPN.Core.Bridge;

/// <summary>Port-Regeln der Routing-Engine (umgesetzt vom <see cref="VpnController"/>). Aufrufe kommen aus beliebigen Threads.</summary>
public interface IPortRules
{
    /// <summary>Leitet den lokalen Port durch den Tunnel. false: die Regel greift nicht, der Aufrufer darf nichts senden.</summary>
    bool AddPortRule(byte protocol, ushort port, string tunnelId);

    void RemovePortRule(byte protocol, ushort port);
}
