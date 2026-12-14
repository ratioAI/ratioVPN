using System.Collections.Generic;
using System.Threading.Tasks;

namespace RatioConsole.App.Services;

public enum WifiAccess
{
    Allowed,
    /// <summary>Windows verweigert Desktop-Apps den WLAN-Zugriff (Standortzugriff aus).</summary>
    Denied,
    /// <summary>Kein WLAN-Adapter oder die Suche ging schief.</summary>
    Unavailable,
}

/// <summary>Ein WLAN aus der letzten Suche; SignalBars von 0 bis 4.</summary>
public sealed record WifiNetwork(string Ssid, int SignalBars, bool IsSecured, bool IsConnected);

public sealed record WifiScan(WifiAccess Access, IReadOnlyList<WifiNetwork> Networks)
{
    public static WifiScan Failed(WifiAccess access) => new(access, []);
}

/// <summary>WLAN suchen und verbinden (Einstellungen → Netzwerk).</summary>
public interface IWifiNetworks
{
    /// <summary>Sucht neu; jedes Netz einmal, das stärkste Signal zählt. Wirft nie.</summary>
    Task<WifiScan> ScanAsync();

    /// <param name="password">null = ohne Passwort (offenes Netz oder gespeichertes Profil).</param>
    /// <returns>true bei bestehender Verbindung. Wirft nie.</returns>
    Task<bool> ConnectAsync(WifiNetwork network, string? password);
}
