using System.Net;

namespace RatioVPN.Core.Countries;

/// <summary>Öffentliche IP einer Verbindung und das Land, in dem sie liegt ("" = unbekannt).</summary>
public sealed record PublicIpInfo(string Ip, string Country);

/// <summary>
/// Auswertung von Cloudflares Diagnose-Seite: eine Anfrage liefert die öffentliche IP (<c>ip=</c>) und das
/// Land des Ausgangs (<c>loc=</c>, ISO-Code; <c>XX</c> = unbekannt, <c>T1</c> = Tor).
/// </summary>
public static class CloudflareTrace
{
    public const string Url = "https://www.cloudflare.com/cdn-cgi/trace";

    /// <summary>null, wenn keine gültige IP in der Antwort steht (z. B. Fehlerseite).</summary>
    public static PublicIpInfo? Parse(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        string? ip = null, loc = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var key = line[..eq];
            var value = line[(eq + 1)..].Trim();
            if (key == "ip") ip = value;
            else if (key == "loc") loc = value;
        }
        if (ip == null || !IPAddress.TryParse(ip, out var addr)) return null;
        return new PublicIpInfo(addr.ToString(), CountryNames.Normalize(loc));
    }
}
