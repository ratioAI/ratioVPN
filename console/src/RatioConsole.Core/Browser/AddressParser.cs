using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace RatioConsole.Core.Browser;

/// <summary>
/// Macht aus der Eingabe im Suchfeld eine Adresse (Konzept 8.2): mit Schema eine Adresse, mit Leerzeichen eine Suche,
/// wie ein Hostname aussehend „https://“ davor, alles andere eine Suche.
/// </summary>
public static class AddressParser
{
    private const int MaxLabelLength = 63;
    private const int MinTopLevelLength = 2;
    private const int Ipv4Parts = 4;
    private const string Localhost = "localhost";

    /// <summary>Nur http und https öffnen direkt; andere Schemata würden Dateien oder fremde Programme öffnen.</summary>
    private static readonly string[] AllowedSchemes = [Uri.UriSchemeHttp, Uri.UriSchemeHttps];

    private static readonly Regex SchemePrefix = new(@"^([a-zA-Z][a-zA-Z0-9+.\-]*)://", RegexOptions.CultureInvariant);

    /// <returns>Die Adresse zum Öffnen oder null bei leerer Eingabe.</returns>
    public static string? ToUrl(string input, string? searchEngine)
    {
        string text = input.Trim();
        if (text.Length == 0) return null;
        if (SchemePrefix.Match(text) is { Success: true } scheme)
        {
            bool isWeb = AllowedSchemes.Contains(scheme.Groups[1].Value.ToLowerInvariant());
            return isWeb && Uri.TryCreate(text, UriKind.Absolute, out var url) ? url.AbsoluteUri : SearchEngines.SearchUrl(searchEngine, text);
        }
        if (text.Any(char.IsWhiteSpace) || !LooksLikeHost(text)) return SearchEngines.SearchUrl(searchEngine, text);
        return Uri.TryCreate(Uri.UriSchemeHttps + Uri.SchemeDelimiter + text, UriKind.Absolute, out var guessed)
            ? guessed.AbsoluteUri
            : SearchEngines.SearchUrl(searchEngine, text);
    }

    /// <summary>Absolute http- oder https-Adresse, etwa das Ziel eines neuen Fensters, das eine Seite öffnen will.</summary>
    public static bool IsWebAddress(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && AllowedSchemes.Contains(uri.Scheme);

    /// <summary>Host (mit Punkt, localhost oder IP-Adresse) und optional Port; Pfad, Abfrage und Anker danach sind frei.</summary>
    private static bool LooksLikeHost(string text)
    {
        int end = text.IndexOfAny(['/', '?', '#']);
        string authority = end < 0 ? text : text[..end];
        if (!SplitPort(authority, out string host, out string? port)) return false;
        if (port is not null && !IsPort(port)) return false;
        if (host.StartsWith('[')) return host.EndsWith(']') && IPAddress.TryParse(host[1..^1], out var v6) && v6.AddressFamily == AddressFamily.InterNetworkV6;
        return host.Equals(Localhost, StringComparison.OrdinalIgnoreCase) || IsIpv4(host) || IsDomain(host);
    }

    /// <returns>false bei mehr als einem Doppelpunkt außerhalb von [IPv6].</returns>
    private static bool SplitPort(string authority, out string host, out string? port)
    {
        int closing = authority.StartsWith('[') ? authority.IndexOf(']') : -1;
        int colon = authority.IndexOf(':', closing + 1);
        host = colon < 0 ? authority : authority[..colon];
        port = colon < 0 ? null : authority[(colon + 1)..];
        return port is null || !port.Contains(':');
    }

    private static bool IsPort(string port) =>
        port.Length > 0 && port.All(char.IsAsciiDigit) && int.TryParse(port, out int number) && number is >= 1 and <= IPEndPoint.MaxPort;

    private static bool IsIpv4(string host)
    {
        var parts = host.Split('.');
        return parts.Length == Ipv4Parts && parts.All(p => p.Length is > 0 and <= 3 && p.All(char.IsAsciiDigit) && int.Parse(p) <= byte.MaxValue);
    }

    /// <summary>Labels aus Buchstaben (auch Umlaute für IDN), Ziffern und Bindestrich; die Endung nicht nur aus Ziffern.</summary>
    private static bool IsDomain(string host)
    {
        var labels = host.TrimEnd('.').Split('.');
        if (labels.Length < 2) return false;
        string topLevel = labels[^1];
        return labels.All(IsLabel) && topLevel.Length >= MinTopLevelLength && !topLevel.All(char.IsAsciiDigit);
    }

    private static bool IsLabel(string label) =>
        label.Length is > 0 and <= MaxLabelLength
        && !label.StartsWith('-') && !label.EndsWith('-')
        && label.All(c => char.IsLetterOrDigit(c) || c == '-');
}
