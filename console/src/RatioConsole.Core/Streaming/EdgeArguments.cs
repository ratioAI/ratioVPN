using RatioConsole.Core.Browser;

namespace RatioConsole.Core.Streaming;

/// <summary>
/// Startargumente für Microsoft Edge im App-Modus. Mit VPN bekommt Edge dieselben Proxy-Argumente wie der Browser
/// der Konsole (Konzept 8.3).
/// </summary>
public static class EdgeArguments
{
    private const string VpnProfile = "vpn";
    private const string DirectProfile = "direct";
    private const string UserDataDirSwitch = "--user-data-dir=";
    private const char Quote = '"';

    /// <summary>Einzelne Argumente für ProcessStartInfo.ArgumentList, die selbst Anführungszeichen setzt.</summary>
    /// <param name="profileDirectory">Gemeinsamer Ordner der Edge-Profile; darin liegen „vpn“ und „direct“.</param>
    /// <param name="proxyPort">Proxy von Ratio VPN; null = ohne VPN.</param>
    public static IReadOnlyList<string> Build(string url, string profileDirectory, int? proxyPort)
    {
        if (!IsWebAddress(url)) throw new ArgumentException("http- oder https-Adresse ohne Leerzeichen erwartet", nameof(url));
        var arguments = new List<string>
        {
            "--app=" + url,
            "--start-fullscreen",
            UserDataDirSwitch + ProfileFor(profileDirectory, useVpn: proxyPort is not null),
            "--no-first-run",
        };
        if (proxyPort is { } port) arguments.AddRange(ProxyArguments.ForArgumentList(port));
        return arguments;
    }

    /// <summary>
    /// Ein laufendes Edge übernimmt neue Fenster mit demselben Profil und übergeht dabei deren Schalter. Getrennte
    /// Profile verhindern, dass ein Fenster mit VPN in einem Edge ohne Proxy landet oder umgekehrt.
    /// </summary>
    public static string ProfileFor(string profileDirectory, bool useVpn) =>
        Path.Combine(profileDirectory, useVpn ? VpnProfile : DirectProfile);

    /// <summary>Läuft ein Prozess mit dieser Kommandozeile im angegebenen Profilordner?</summary>
    public static bool UsesProfile(string commandLine, string profileDirectory)
    {
        string wanted = Path.TrimEndingDirectorySeparator(profileDirectory);
        int at = 0;
        while ((at = commandLine.IndexOf(UserDataDirSwitch, at, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            bool isArgumentQuoted = at > 0 && commandLine[at - 1] == Quote;
            at += UserDataDirSwitch.Length;
            string value = Path.TrimEndingDirectorySeparator(ValueAt(commandLine, at, isArgumentQuoted));
            if (value.Length > 0 && string.Equals(value, wanted, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static bool IsWebAddress(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
        && !url.Any(c => char.IsWhiteSpace(c) || c == Quote);

    /// <summary>
    /// Wert eines Schalters. Chromium setzt nur den Wert in Anführungszeichen, ArgumentList das ganze Argument; in
    /// beiden Fällen endet der Wert erst am nächsten Anführungszeichen, sonst schon am Leerzeichen.
    /// </summary>
    private static string ValueAt(string commandLine, int start, bool isArgumentQuoted)
    {
        bool isValueQuoted = start < commandLine.Length && commandLine[start] == Quote;
        if (isValueQuoted) start++;
        int end = isValueQuoted || isArgumentQuoted
            ? commandLine.IndexOf(Quote, start)
            : commandLine.IndexOfAny([Quote, ' ', '\t'], start);
        return end < 0 ? commandLine[start..] : commandLine[start..end];
    }
}
