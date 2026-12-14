using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using RatioConsole.Core.Phone;

namespace RatioConsole.App.Windows;

/// <summary>Adresse der Konsole im Heimnetz, für den QR-Code der Handy-Tastatur.</summary>
public static class LanAddress
{
    /// <summary>
    /// Erste aktive Ethernet- oder WLAN-Verbindung mit privater IPv4. Verbindungen mit Gateway kommen zuerst,
    /// damit virtuelle Adapter (Hyper-V, VPN) nicht vor dem echten Heimnetz landen.
    /// </summary>
    public static IPAddress? Find()
    {
        NetworkInterface[] interfaces;
        try
        {
            interfaces = NetworkInterface.GetAllNetworkInterfaces();
        }
        catch (NetworkInformationException)
        {
            // Ohne lesbare Netzwerkliste gibt es keine Adresse; der Aufrufer zeigt dann einen Hinweis.
            return null;
        }
        return interfaces
            .Where(n => n.OperationalStatus == OperationalStatus.Up && IsEthernetOrWifi(n.NetworkInterfaceType))
            .Select(n => n.GetIPProperties())
            .OrderByDescending(p => p.GatewayAddresses.Count > 0)
            .SelectMany(p => p.UnicastAddresses.Select(u => u.Address))
            .FirstOrDefault(PhoneRequestGuard.IsLanIpv4);
    }

    private static bool IsEthernetOrWifi(NetworkInterfaceType type) => type is NetworkInterfaceType.Ethernet
        or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT or NetworkInterfaceType.FastEthernetFx
        or NetworkInterfaceType.Ethernet3Megabit or NetworkInterfaceType.Wireless80211;
}
