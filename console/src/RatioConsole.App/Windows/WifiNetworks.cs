using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using RatioConsole.App.Services;
using RatioConsole.Core.Diagnostics;
using Windows.Devices.WiFi;
using Windows.Networking.Connectivity;
using Windows.Security.Credentials;

namespace RatioConsole.App.Windows;

/// <summary>
/// WLAN über die WinRT-Schnittstelle des ersten Adapters. Windows erlaubt Desktop-Apps das Suchen nur, wenn der
/// Standortzugriff für Desktop-Apps an ist; sonst meldet die Suche „verweigert“.
/// </summary>
public sealed class WifiNetworks : IWifiNetworks
{
    private const int MaxSignalBars = 4;

    private readonly FileLog _log;
    private readonly Dictionary<string, WiFiAvailableNetwork> _lastScan = new(StringComparer.Ordinal);
    private WiFiAdapter? _adapter;

    public WifiNetworks(FileLog log) => _log = log;

    public async Task<WifiScan> ScanAsync()
    {
        try
        {
            if (await WiFiAdapter.RequestAccessAsync() != WiFiAccessStatus.Allowed) return WifiScan.Failed(WifiAccess.Denied);
            var adapters = await WiFiAdapter.FindAllAdaptersAsync();
            if (adapters.Count == 0) return WifiScan.Failed(WifiAccess.Unavailable);
            _adapter = adapters[0];
            await _adapter.ScanAsync();
            string? connected = await ConnectedSsidAsync(_adapter);
            return new WifiScan(WifiAccess.Allowed, Collect(_adapter.NetworkReport.AvailableNetworks, connected));
        }
        catch (UnauthorizedAccessException)
        {
            return WifiScan.Failed(WifiAccess.Denied);
        }
        catch (COMException ex)
        {
            _log.Write($"WLAN-Suche fehlgeschlagen: {ex.Message}");
            return WifiScan.Failed(WifiAccess.Unavailable);
        }
    }

    public async Task<bool> ConnectAsync(WifiNetwork network, string? password)
    {
        if (_adapter is null || !_lastScan.TryGetValue(network.Ssid, out var available)) return false;
        try
        {
            var result = password is null
                ? await _adapter.ConnectAsync(available, WiFiReconnectionKind.Automatic)
                : await _adapter.ConnectAsync(available, WiFiReconnectionKind.Automatic, new PasswordCredential { Password = password });
            if (result.ConnectionStatus == WiFiConnectionStatus.Success) return true;
            _log.Write($"WLAN {network.Ssid}: {result.ConnectionStatus}");
            return false;
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException)
        {
            _log.Write($"WLAN {network.Ssid} nicht verbunden: {ex.Message}");
            return false;
        }
    }

    /// <summary>Jedes Netz einmal (mehrere Zugangspunkte senden dieselbe SSID), versteckte Netze ohne Namen nicht.</summary>
    private List<WifiNetwork> Collect(IReadOnlyList<WiFiAvailableNetwork> networks, string? connectedSsid)
    {
        _lastScan.Clear();
        foreach (var network in networks.Where(n => !string.IsNullOrEmpty(n.Ssid)).OrderByDescending(n => n.SignalBars))
        {
            _lastScan.TryAdd(network.Ssid, network);
        }
        return _lastScan.Values
            .Select(n => new WifiNetwork(n.Ssid, Math.Clamp((int)n.SignalBars, 0, MaxSignalBars), IsSecured(n), n.Ssid == connectedSsid))
            .ToList();
    }

    private static bool IsSecured(WiFiAvailableNetwork network) =>
        network.SecuritySettings.NetworkAuthenticationType is not (NetworkAuthenticationType.Open80211 or NetworkAuthenticationType.None);

    private static async Task<string?> ConnectedSsidAsync(WiFiAdapter adapter)
    {
        var profile = await adapter.NetworkAdapter.GetConnectedProfileAsync();
        return profile is { IsWlanConnectionProfile: true } ? profile.WlanConnectionProfileDetails.GetConnectedSsid() : null;
    }
}
