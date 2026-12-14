using RatioConsole.Core.Vpn;

namespace RatioConsole.Core.Browser;

/// <summary>
/// Startargumente für Chromium (WebView2, Edge) über den SOCKS5-Proxy von Ratio VPN. Hostnamen gehen an den Proxy,
/// lokal wird nichts aufgelöst, und WebRTC nimmt keinen UDP-Weg am Proxy vorbei (Konzept 8.2).
/// </summary>
public static class ProxyArguments
{
    private const string HostResolverRules = "MAP * ~NOTFOUND , EXCLUDE 127.0.0.1";
    private const string HostResolverSwitch = "--host-resolver-rules=";
    private const string WebRtcPolicy = "--force-webrtc-ip-handling-policy=disable_non_proxied_udp";

    /// <summary>Eine Zeile für WebView2; der Wert mit Leerzeichen steht in Anführungszeichen.</summary>
    public static string ForPort(int port) =>
        $"{ProxyServer(port)} {HostResolverSwitch}\"{HostResolverRules}\" {WebRtcPolicy}";

    /// <summary>Einzelne Argumente für ProcessStartInfo.ArgumentList (Edge), die selbst Anführungszeichen setzt.</summary>
    public static IReadOnlyList<string> ForArgumentList(int port) =>
        [ProxyServer(port), HostResolverSwitch + HostResolverRules, WebRtcPolicy];

    private static string ProxyServer(int port)
    {
        if (port is < BridgeMessages.MinPort or > BridgeMessages.MaxPort) throw new ArgumentOutOfRangeException(nameof(port));
        return $"--proxy-server=socks5://127.0.0.1:{port}";
    }
}
