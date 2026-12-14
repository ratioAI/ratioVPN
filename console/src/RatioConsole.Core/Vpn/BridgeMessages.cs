using System.Net;
using System.Text;
using System.Text.Json;

namespace RatioConsole.Core.Vpn;

/// <summary>Operationen, die Ratio VPN der Konsole über die Pipe erlaubt (Konzept 9.1 und 9.4).</summary>
public static class BridgeOps
{
    public const string Hello = "hello";
    public const string Status = "status";
    public const string Connect = "connect";
    public const string Assign = "assign";
    public const string Release = "release";
    public const string KillSwitch = "killswitch";
    public const string Subscribe = "subscribe";
}

/// <summary>Fehlercodes in Antworten von Ratio VPN.</summary>
public static class BridgeErrors
{
    public const string BadRequest = "bad-request";
    public const string UnknownOp = "unknown-op";
    public const string TooLong = "too-long";
    /// <summary>„Ratio Console erlauben“ ist in Ratio VPN aus.</summary>
    public const string Disabled = "disabled";
    /// <summary>Das Land hat in Ratio VPN keine Verbindung.</summary>
    public const string NoServer = "no-server";
    public const string Failed = "failed";
    /// <summary>Kein Code von Ratio VPN: die Antwort selbst war unbrauchbar.</summary>
    public const string InvalidReply = "invalid-reply";
}

/// <summary>Zustände einer Verbindung, wie Ratio VPN sie im Status meldet.</summary>
public static class BridgeStates
{
    public const string Connected = "connected";
    public const string Connecting = "connecting";
    public const string Down = "down";
    public const string Off = "off";
}

public enum BridgeEventKind
{
    /// <summary>Kein Server des Landes ist mehr verbunden.</summary>
    Down,
    Up,
    /// <summary>Ein anderer Server desselben Landes hat übernommen.</summary>
    Failover,
    /// <summary>Neue öffentliche IP.</summary>
    Ip,
    KillSwitch,
}

/// <summary>Ereignis ohne Anfrage, z. B. <c>{"event":"down","country":"DE"}</c>.</summary>
public sealed record BridgeEvent(BridgeEventKind Kind, string? Country = null, string? Tunnel = null, string? PublicIp = null, bool? On = null);

public sealed record BridgeHello(int Version, string App, bool IsEnabled);

/// <summary>Ein laufender Proxy in Ratio VPN.</summary>
public sealed record BridgeProxy(int Port, string Country, string? Tunnel, string State);

public sealed record BridgeStatus(bool KillSwitch, IReadOnlyList<VpnConnection> Connections, IReadOnlyList<BridgeProxy> Proxies)
{
    /// <summary>
    /// Zustand des gewählten Landes: verbunden, sobald es einen bereiten Server hat, sonst „verbindet“ oder „getrennt“.
    /// Ohne Verbindung für das Land trägt der Zustand den Code „no-server“.
    /// </summary>
    public VpnSnapshot SnapshotFor(string country)
    {
        var mine = Connections.Where(c => IsSameCountry(c.Country, country)).ToList();
        if (mine.Count == 0) return new VpnSnapshot(VpnState.Down, country, Problem: BridgeErrors.NoServer);

        var current = CurrentConnection(mine, country);
        if (current is not null) return new VpnSnapshot(VpnState.Connected, country, current.PublicIp, current.Name);
        var waiting = mine.FirstOrDefault(c => c.State is BridgeStates.Connected or BridgeStates.Connecting);
        return waiting is null
            ? new VpnSnapshot(VpnState.Down, country)
            : new VpnSnapshot(VpnState.Connecting, country, TunnelName: waiting.Name);
    }

    /// <summary>
    /// Hat das Land einen Proxy, zählt nur dessen Server. Ratio VPN nimmt dafür erst Server, deren Land in dieser Sitzung
    /// bestätigt ist; bis dahin steht ein Server schon als „verbunden“ im Status, der Proxy lehnt aber alles ab. Ohne
    /// Proxy genügt ein verbundener Server.
    /// </summary>
    private VpnConnection? CurrentConnection(List<VpnConnection> mine, string country)
    {
        var proxy = Proxies.FirstOrDefault(p => IsSameCountry(p.Country, country));
        if (proxy is null) return mine.FirstOrDefault(c => c.State == BridgeStates.Connected);
        return proxy.State == BridgeStates.Connected && proxy.Tunnel is { } tunnel ? mine.FirstOrDefault(c => c.Id == tunnel) : null;
    }

    private static bool IsSameCountry(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Ratio VPN hat eine Anfrage mit einem Fehlercode beantwortet.</summary>
public class BridgeException(string error) : Exception($"Ratio VPN meldet „{error}“")
{
    public string Error { get; } = error;
}

/// <summary>„Ratio Console erlauben“ ist in Ratio VPN ausgeschaltet.</summary>
public sealed class BridgeDisabledException() : BridgeException(BridgeErrors.Disabled);

/// <summary>Antwort auf eine Anfrage; Body ist das ganze Objekt, die Felder hängen von der Operation ab.</summary>
public sealed record BridgeReply(long Id, bool IsOk, string? Error, JsonElement Body);

/// <summary>
/// Zeilen des Pipe-Protokolls: JSON, eine Nachricht pro Zeile, UTF-8. Alles, was von der Pipe kommt, wird hier
/// geprüft; unbrauchbare Felder fallen weg, statt die Konsole zu stören.
/// </summary>
public static class BridgeMessages
{
    public const int MaxLineBytes = 64 * 1024;
    public const byte LineEnd = (byte)'\n';
    public const int MinPort = 1;
    public const int MaxPort = 65535;
    private const int MaxJsonDepth = 8;
    private const int CountryCodeLength = 2;

    private static readonly JsonDocumentOptions ParseOptions = new() { MaxDepth = MaxJsonDepth };

    /// <summary>UTF-8 ohne Ersatzzeichen: eine kaputte Zeile wird verworfen statt halb gelesen.</summary>
    internal static readonly Encoding StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly Dictionary<string, BridgeEventKind> EventNames = new(StringComparer.Ordinal)
    {
        ["down"] = BridgeEventKind.Down,
        ["up"] = BridgeEventKind.Up,
        ["failover"] = BridgeEventKind.Failover,
        ["ip"] = BridgeEventKind.Ip,
        ["killswitch"] = BridgeEventKind.KillSwitch,
    };

    /// <summary>Zweistelliger Ländercode in Großbuchstaben, so wie Ratio VPN ihn verlangt.</summary>
    public static bool IsCountryCode(string? value) =>
        value is { Length: CountryCodeLength } && value.All(c => c is >= 'A' and <= 'Z');

    /// <summary>Anfrage als UTF-8-Zeile mit Zeilenende; args enthält nur Zeichenketten, Zahlen und Wahrheitswerte.</summary>
    public static byte[] RequestLine(long id, string op, IReadOnlyDictionary<string, object>? args = null)
    {
        var message = new Dictionary<string, object> { ["id"] = id, ["op"] = op };
        if (args is not null)
        {
            foreach (var (name, value) in args) message[name] = value;
        }
        return [.. JsonSerializer.SerializeToUtf8Bytes(message), LineEnd];
    }

    /// <summary>Liest eine Zeile: Antwort oder Ereignis. Unlesbares und unbekannte Ereignisse ergeben false.</summary>
    public static bool TryParse(string line, out BridgeReply? reply, out BridgeEvent? ev)
    {
        reply = null;
        ev = null;
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(line, ParseOptions);
        }
        catch (JsonException)
        {
            return false;
        }
        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;
            if (root.TryGetProperty("event", out _))
            {
                ev = ReadEvent(root);
                return ev is not null;
            }
            reply = ReadReply(root);
            return reply is not null;
        }
    }

    public static BridgeHello ReadHello(JsonElement body) => new(
        GetInt(body, "version") ?? 0,
        GetText(body, "app") ?? "",
        GetBool(body, "enabled") ?? false);

    public static BridgeStatus ReadStatus(JsonElement body)
    {
        var connections = GetObjects(body, "connections").Select(ReadConnection).OfType<VpnConnection>().ToList();
        var proxies = GetObjects(body, "proxies").Select(ReadProxy).OfType<BridgeProxy>().ToList();
        return new BridgeStatus(GetBool(body, "killSwitch") ?? false, connections, proxies);
    }

    /// <summary>Antwort auf assign; ohne gültigen Port ist sie wertlos, weil der Browser sonst ohne Proxy liefe.</summary>
    public static ProxyLease ReadLease(JsonElement body, string country)
    {
        if (GetInt(body, "port") is not { } port || port is < MinPort or > MaxPort) throw new BridgeException(BridgeErrors.InvalidReply);
        return new ProxyLease(port, country, GetText(body, "tunnel"), ValidIpOrNull(GetText(body, "publicIp")));
    }

    public static bool ReadKillSwitch(JsonElement body) => GetBool(body, "killSwitch") ?? false;

    private static BridgeReply? ReadReply(JsonElement root)
    {
        if (!root.TryGetProperty("id", out var idElement) || idElement.ValueKind != JsonValueKind.Number) return null;
        if (!idElement.TryGetInt64(out long id) || GetBool(root, "ok") is not { } ok) return null;
        string? error = ok ? null : GetText(root, "error") ?? BridgeErrors.Failed;
        return new BridgeReply(id, ok, error, root.Clone());
    }

    private static BridgeEvent? ReadEvent(JsonElement root)
    {
        if (GetText(root, "event") is not { } name || !EventNames.TryGetValue(name, out var kind)) return null;
        return new BridgeEvent(kind, GetCountry(root), GetText(root, "tunnel"), ValidIpOrNull(GetText(root, "publicIp")), GetBool(root, "on"));
    }

    private static VpnConnection? ReadConnection(JsonElement item)
    {
        if (GetText(item, "id") is not { } id) return null;
        return new VpnConnection(id, GetText(item, "name") ?? id, GetCountry(item) ?? "", GetState(item), ValidIpOrNull(GetText(item, "publicIp")));
    }

    private static BridgeProxy? ReadProxy(JsonElement item)
    {
        if (GetInt(item, "port") is not { } port || port is < MinPort or > MaxPort || GetCountry(item) is not { } country) return null;
        return new BridgeProxy(port, country, GetText(item, "tunnel"), GetState(item));
    }

    /// <summary>Unbekannte Zustände gelten als „aus“, damit nie etwas fälschlich als verbunden erscheint.</summary>
    private static string GetState(JsonElement item) => GetText(item, "state") switch
    {
        BridgeStates.Connected => BridgeStates.Connected,
        BridgeStates.Connecting => BridgeStates.Connecting,
        BridgeStates.Down => BridgeStates.Down,
        _ => BridgeStates.Off,
    };

    private static string? GetCountry(JsonElement item) => GetText(item, "country") is { } value && IsCountryCode(value) ? value : null;

    private static string? ValidIpOrNull(string? value) => value is not null && IPAddress.TryParse(value, out _) ? value : null;

    private static IEnumerable<JsonElement> GetObjects(JsonElement body, string name) =>
        body.TryGetProperty(name, out var array) && array.ValueKind == JsonValueKind.Array
            ? array.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object).ToList()
            : [];

    private static string? GetText(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int? GetInt(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) ? number : null;

    private static bool? GetBool(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : null;
}
