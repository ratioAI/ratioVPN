using RatioConsole.Core.Vpn;

namespace RatioConsole.Core.Browser;

/// <summary>
/// Startargumente für Chromium (WebView2, Edge) über den SOCKS5-Proxy von Ratio VPN. Hostnamen gehen an den Proxy,
/// lokal wird nichts aufgelöst, und WebRTC nimmt keinen UDP-Weg am Proxy vorbei (Konzept 8.2).
/// </summary>
public static class ProxyArguments
{
    public static string ForPort(int port)
    {
        if (port is < BridgeMessages.MinPort or > BridgeMessages.MaxPort) throw new ArgumentOutOfRangeException(nameof(port));
        return $"--proxy-server=socks5://127.0.0.1:{port} "
            + "--host-resolver-rules=\"MAP * ~NOTFOUND , EXCLUDE 127.0.0.1\" "
            + "--force-webrtc-ip-handling-policy=disable_non_proxied_udp";
    }
}
