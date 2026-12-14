using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RatioVPN.Core.Bridge;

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

public static class BridgeErrors
{
    public const string BadRequest = "bad-request";
    public const string UnknownOp = "unknown-op";
    public const string TooLong = "too-long";
    public const string Disabled = "disabled";
    public const string NoServer = "no-server";
    /// <summary>Unerwarteter Fehler in Ratio VPN (steht im Protokoll); die Verbindung bleibt offen.</summary>
    public const string Failed = "failed";
}

public static class BridgeEvents
{
    public const string Down = "down";
    public const string Up = "up";
    public const string Failover = "failover";
    public const string Ip = "ip";
    public const string KillSwitch = "killswitch";
}

/// <summary>Geprüfte Anfrage. Country, Port und On sind gesetzt, wenn die Operation sie braucht.</summary>
public sealed record BridgeRequest(long Id, string Op, string? Country = null, int? Port = null, bool? On = null);

/// <summary>Antwort: <c>{"id":1,"ok":true,…}</c> bzw. <c>{"id":1,"ok":false,"error":"…"}</c>.</summary>
public abstract record BridgeReply
{
    /// <summary>null, wenn die Anfrage keine lesbare ID hatte.</summary>
    [JsonPropertyOrder(-2)]
    public long? Id { get; init; }

    [JsonPropertyOrder(-1)]
    public bool Ok { get; protected init; } = true;
}

public sealed record ErrorReply : BridgeReply
{
    public ErrorReply(string error)
    {
        Error = error;
        Ok = false;
    }

    public string Error { get; }
}

public sealed record OkReply : BridgeReply;

public sealed record HelloReply(int Version, string App, bool Enabled) : BridgeReply;

public sealed record ConnectionStatus(string Id, string Name, string Country, string State, string? PublicIp);

public sealed record ProxyStatus(int Port, string Country, string? Tunnel, string State);

public sealed record StatusReply(bool KillSwitch, IReadOnlyList<ConnectionStatus> Connections, IReadOnlyList<ProxyStatus> Proxies) : BridgeReply;

public sealed record AssignReply(int Port, string? Tunnel, string? PublicIp) : BridgeReply;

public sealed record KillSwitchReply(bool KillSwitch) : BridgeReply;

/// <summary>Ereignis ohne ID, z. B. <c>{"event":"down","country":"DE"}</c>. Leere Felder fehlen in der Zeile.</summary>
public sealed record BridgeEvent(string Event, string? Country = null, string? Tunnel = null, string? PublicIp = null, bool? On = null);

/// <summary>
/// Named-Pipe-Protokoll zwischen Ratio Console und Ratio VPN: JSON, eine Nachricht pro Zeile, UTF-8. Alles, was über die
/// Pipe kommt, wird hier geprüft, bevor es eine Operation erreicht.
/// </summary>
public static class BridgeProtocol
{
    public const int Version = 1;
    public const int MaxLineBytes = 64 * 1024;
    private const int MaxJsonDepth = 4;
    private const int CountryCodeLength = 2;
    private const int MinPort = 1;
    private const int MaxPort = 65535;

    private static readonly JsonDocumentOptions ParseOptions = new() { MaxDepth = MaxJsonDepth, AllowDuplicateProperties = false };

    private static readonly JsonSerializerOptions ReplyOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private static readonly JsonSerializerOptions EventOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Liest eine Zeile. Bei false enthält error die fertige Fehlerantwort (mit ID, soweit sie lesbar war).</summary>
    public static bool TryParse(string line, [NotNullWhen(true)] out BridgeRequest? request, [NotNullWhen(false)] out ErrorReply? error)
    {
        request = null;
        error = null;
        if (Encoding.UTF8.GetByteCount(line) > MaxLineBytes)
        {
            error = new ErrorReply(BridgeErrors.TooLong);
            return false;
        }
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(line, ParseOptions);
        }
        catch (JsonException)
        {
            error = new ErrorReply(BridgeErrors.BadRequest);
            return false;
        }
        using (document)
        {
            error = Read(document.RootElement, out request);
            return error == null;
        }
    }

    private static ErrorReply? Read(JsonElement root, out BridgeRequest? request)
    {
        request = null;
        if (root.ValueKind != JsonValueKind.Object || !TryGetId(root, out var id)) return new ErrorReply(BridgeErrors.BadRequest);
        if (!root.TryGetProperty("op", out var opElement) || opElement.ValueKind != JsonValueKind.String)
            return new ErrorReply(BridgeErrors.BadRequest) { Id = id };

        var op = opElement.GetString()!;
        request = op switch
        {
            BridgeOps.Hello or BridgeOps.Status or BridgeOps.Subscribe => new BridgeRequest(id, op),
            BridgeOps.Connect or BridgeOps.Assign => TryGetCountry(root, out var country) ? new BridgeRequest(id, op, Country: country) : null,
            BridgeOps.Release => TryGetPort(root, out var port) ? new BridgeRequest(id, op, Port: port) : null,
            BridgeOps.KillSwitch => TryGetBool(root, "on", out var on) ? new BridgeRequest(id, op, On: on) : null,
            _ => null,
        };
        if (request != null) return null;
        bool known = op is BridgeOps.Connect or BridgeOps.Assign or BridgeOps.Release or BridgeOps.KillSwitch;
        return new ErrorReply(known ? BridgeErrors.BadRequest : BridgeErrors.UnknownOp) { Id = id };
    }

    private static bool TryGetId(JsonElement root, out long id)
    {
        id = 0;
        return root.TryGetProperty("id", out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out id) && id >= 0;
    }

    /// <summary>Zweistelliger Ländercode in Großbuchstaben (^[A-Z]{2}$).</summary>
    private static bool TryGetCountry(JsonElement root, out string country)
    {
        country = "";
        if (!root.TryGetProperty("country", out var e) || e.ValueKind != JsonValueKind.String) return false;
        var value = e.GetString()!;
        if (value.Length != CountryCodeLength || !value.All(c => c is >= 'A' and <= 'Z')) return false;
        country = value;
        return true;
    }

    private static bool TryGetPort(JsonElement root, out int port)
    {
        port = 0;
        return root.TryGetProperty("port", out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out port)
               && port is >= MinPort and <= MaxPort;
    }

    private static bool TryGetBool(JsonElement root, string name, out bool value)
    {
        value = false;
        if (!root.TryGetProperty(name, out var e) || e.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return false;
        value = e.GetBoolean();
        return true;
    }

    public static string Serialize(BridgeReply reply) => JsonSerializer.Serialize(reply, reply.GetType(), ReplyOptions);

    public static string Serialize(BridgeEvent ev) => JsonSerializer.Serialize(ev, EventOptions);

    public static string StateName(BridgeConnectionState state) => state switch
    {
        BridgeConnectionState.Connected => "connected",
        BridgeConnectionState.Connecting => "connecting",
        BridgeConnectionState.Down => "down",
        _ => "off",
    };
}
