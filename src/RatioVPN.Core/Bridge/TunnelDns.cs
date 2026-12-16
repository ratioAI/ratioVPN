using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using RatioVPN.Core.Net;

namespace RatioVPN.Core.Bridge;

/// <summary>Adressen aus einer DNS-Antwort und wie lange sie gelten dürfen.</summary>
public readonly record struct DnsAnswer(IReadOnlyList<IPAddress> Addresses, TimeSpan Ttl);

/// <summary>
/// Löst Namen für den Proxy über den DNS-Server eines Tunnels auf (nur A-Einträge). Der UDP-Socket bekommt dafür eine
/// Port-Regel, die Anfrage geht also nie am Tunnel vorbei. Antworten werden nach TTL zwischengespeichert, höchstens 5 Minuten.
/// </summary>
public sealed class TunnelDns
{
    public const int MaxTtlSeconds = 300;
    private const int DnsPort = 53;
    private const int Attempts = 2;
    private const int MaxCacheEntries = 4096;
    private const int ReceiveBufferSize = 4096;

    private const int HeaderLength = 12;
    private const int FlagsOffset = 2;
    private const int QuestionCountOffset = 4;
    private const int AnswerCountOffset = 6;
    /// <summary>Nach dem Namen einer Frage: QTYPE und QCLASS.</summary>
    private const int QuestionFixedLength = 4;
    /// <summary>Nach dem Namen eines Eintrags: TYPE, CLASS, TTL, RDLENGTH.</summary>
    private const int RecordFixedLength = 10;
    private const int RecordClassOffset = 2;
    private const int RecordTtlOffset = 4;
    private const int RecordLengthOffset = 8;
    private const int MaxNameLength = 253;
    private const int MaxLabelLength = 63;
    private const ushort TypeA = 1;
    private const ushort ClassIn = 1;
    private const ushort FlagRecursionDesired = 0x0100;
    private const ushort FlagResponse = 0x8000;
    private const int OpcodeMask = 0x7800;
    private const int RcodeMask = 0x000F;
    private const byte PointerMask = 0xC0;
    private const int PointerOffsetMask = 0x3F;
    private const int IPv4Length = 4;

    private static readonly IReadOnlyList<IPAddress> None = Array.Empty<IPAddress>();

    private readonly IPortRules _rules;
    private readonly Func<string, IPAddress?> _serverFor;
    private readonly ConcurrentDictionary<(string Tunnel, string Name), CacheEntry> _cache = new();

    private sealed record CacheEntry(IReadOnlyList<IPAddress> Addresses, long ExpiresAt);

    /// <summary>Zeitquelle in Millisekunden (Tests drehen sie weiter).</summary>
    internal Func<long> Ticks = () => Environment.TickCount64;

    /// <summary>Nur für Tests: Port des DNS-Servers (ein Test-Server darf nicht auf 53 lauschen müssen).</summary>
    internal int ServerPort { get; init; } = DnsPort;

    /// <summary>Wartezeit je Versuch.</summary>
    internal TimeSpan AttemptTimeout { get; init; } = TimeSpan.FromSeconds(3);

    /// <param name="serverFor">DNS-Server eines Tunnels (erste IPv4 aus DNS =, sonst 1.1.1.1) oder null, wenn er keinen hat.</param>
    public TunnelDns(IPortRules rules, Func<string, IPAddress?> serverFor)
    {
        _rules = rules;
        _serverFor = serverFor;
    }

    /// <summary>IPv4-Adressen des Namens über den Tunnel; leer, wenn er sich nicht auflösen lässt.</summary>
    public async Task<IReadOnlyList<IPAddress>> ResolveAsync(string tunnelId, string host, CancellationToken ct)
    {
        if (TryParseIPv4Literal(host, out var literal)) return new[] { literal };
        var name = host.TrimEnd('.').ToLowerInvariant();
        if (!IsValidName(name)) return None;

        var key = (tunnelId, name);
        long now = Ticks();
        if (_cache.TryGetValue(key, out var hit) && hit.ExpiresAt > now) return hit.Addresses;

        var server = _serverFor(tunnelId);
        if (server == null) return None;
        var answer = await QueryAsync(tunnelId, server, name, ct).ConfigureAwait(false);
        if (answer == null) return None;
        if (answer.Value.Addresses.Count > 0 && answer.Value.Ttl > TimeSpan.Zero)
            StoreInCache(key, new CacheEntry(answer.Value.Addresses, now + (long)answer.Value.Ttl.TotalMilliseconds));
        return answer.Value.Addresses;
    }

    private async Task<DnsAnswer?> QueryAsync(string tunnelId, IPAddress server, string name, CancellationToken ct)
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        socket.Bind(new IPEndPoint(IPAddress.Any, 0));
        var port = (ushort)((IPEndPoint)socket.LocalEndPoint!).Port;
        if (!_rules.AddPortRule(IpProto.Udp, port, tunnelId)) return null;
        try
        {
            ushort id = (ushort)RandomNumberGenerator.GetInt32(ushort.MaxValue + 1);
            var query = BuildQuery(name, id);
            var target = new IPEndPoint(server, ServerPort);
            for (int attempt = 0; attempt < Attempts; attempt++)
            {
                var answer = await QueryOnceAsync(socket, query, target, id, ct).ConfigureAwait(false);
                if (answer != null) return answer;
            }
            return null;
        }
        finally
        {
            // Erst schließen, dann die Regel entfernen: von diesem Port kann danach nichts mehr direkt hinausgehen.
            socket.Close();
            _rules.RemovePortRule(IpProto.Udp, port);
        }
    }

    /// <summary>Anfrage senden und bis zur passenden Antwort warten; null nach Zeitablauf oder Netzfehler.</summary>
    private async Task<DnsAnswer?> QueryOnceAsync(Socket socket, byte[] query, IPEndPoint server, ushort id, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(AttemptTimeout);
        var buffer = new byte[ReceiveBufferSize];
        try
        {
            await socket.SendToAsync(query, SocketFlags.None, server, timeout.Token).ConfigureAwait(false);
            while (true)
            {
                var result = await socket.ReceiveFromAsync(buffer, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0), timeout.Token)
                    .ConfigureAwait(false);
                // Antworten anderer Absender oder mit fremder ID sind keine Antwort auf diese Anfrage.
                if (!server.Equals(result.RemoteEndPoint)) continue;
                if (TryParseAnswer(buffer.AsSpan(0, result.ReceivedBytes), id, out var answer)) return answer;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
        catch (SocketException)
        {
            // z. B. „Port nicht erreichbar“ vom Server: wie eine ausgebliebene Antwort behandeln, der nächste Versuch folgt.
            return null;
        }
    }

    private void StoreInCache((string, string) key, CacheEntry entry)
    {
        if (_cache.Count >= MaxCacheEntries)
        {
            long now = Ticks();
            foreach (var kv in _cache)
                if (kv.Value.ExpiresAt <= now) _cache.TryRemove(kv.Key, out _);
            if (_cache.Count >= MaxCacheEntries) _cache.Clear();
        }
        _cache[key] = entry;
    }

    /// <summary>Nur „a.b.c.d“ gilt als Adresse; IPAddress.TryParse nähme auch Kurzformen wie „1.2“.</summary>
    private static bool TryParseIPv4Literal(string host, out IPAddress address)
    {
        address = IPAddress.None;
        if (host.Count(c => c == '.') != 3 || !IPAddress.TryParse(host, out var parsed)) return false;
        if (parsed.AddressFamily != AddressFamily.InterNetwork) return false;
        address = parsed;
        return true;
    }

    /// <summary>Kleingeschriebener Name: höchstens 253 Zeichen, Labels 1–63 Zeichen aus Buchstaben, Ziffern, '-' und '_'.</summary>
    public static bool IsValidName(string name)
    {
        if (name.Length == 0 || name.Length > MaxNameLength) return false;
        foreach (var label in name.Split('.'))
        {
            if (label.Length == 0 || label.Length > MaxLabelLength) return false;
            foreach (var c in label)
                if (c is not ((>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '_')) return false;
        }
        return true;
    }

    /// <summary>A-Anfrage mit Rekursionswunsch. Der Name muss <see cref="IsValidName"/> erfüllen.</summary>
    public static byte[] BuildQuery(string name, ushort id)
    {
        if (!IsValidName(name)) throw new ArgumentException("Ungültiger DNS-Name.", nameof(name));
        var bytes = new List<byte>();
        var header = new byte[HeaderLength];
        BinaryPrimitives.WriteUInt16BigEndian(header, id);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(FlagsOffset), FlagRecursionDesired);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(QuestionCountOffset), 1);
        bytes.AddRange(header);
        foreach (var label in name.Split('.'))
        {
            bytes.Add((byte)label.Length);
            bytes.AddRange(Encoding.ASCII.GetBytes(label));
        }
        bytes.Add(0);
        bytes.AddRange(new byte[] { 0, (byte)TypeA, 0, (byte)ClassIn });
        return bytes.ToArray();
    }

    /// <summary>
    /// Liest eine Antwort: false, wenn sie nicht zu dieser Anfrage passt oder kaputt ist (dann weiter warten). Bei einem
    /// Fehlercode (z. B. NXDOMAIN) ist die Liste leer. A-Einträge aus CNAME-Ketten zählen mit; TTL höchstens 300 s.
    /// </summary>
    public static bool TryParseAnswer(ReadOnlySpan<byte> msg, ushort id, out DnsAnswer answer)
    {
        answer = default;
        if (msg.Length < HeaderLength || BinaryPrimitives.ReadUInt16BigEndian(msg) != id) return false;
        ushort flags = BinaryPrimitives.ReadUInt16BigEndian(msg[FlagsOffset..]);
        if ((flags & FlagResponse) == 0 || (flags & OpcodeMask) != 0) return false;
        if ((flags & RcodeMask) != 0)
        {
            answer = new DnsAnswer(None, TimeSpan.Zero);
            return true;
        }

        int questions = BinaryPrimitives.ReadUInt16BigEndian(msg[QuestionCountOffset..]);
        int answers = BinaryPrimitives.ReadUInt16BigEndian(msg[AnswerCountOffset..]);
        int offset = HeaderLength;
        for (int i = 0; i < questions; i++)
        {
            if (!TrySkipName(msg, ref offset)) return false;
            offset += QuestionFixedLength;
            if (offset > msg.Length) return false;
        }

        var addresses = new List<IPAddress>();
        uint ttl = MaxTtlSeconds;
        for (int i = 0; i < answers; i++)
        {
            if (!TrySkipName(msg, ref offset) || offset + RecordFixedLength > msg.Length) return false;
            ushort type = BinaryPrimitives.ReadUInt16BigEndian(msg[offset..]);
            ushort cls = BinaryPrimitives.ReadUInt16BigEndian(msg[(offset + RecordClassOffset)..]);
            uint recordTtl = BinaryPrimitives.ReadUInt32BigEndian(msg[(offset + RecordTtlOffset)..]);
            int length = BinaryPrimitives.ReadUInt16BigEndian(msg[(offset + RecordLengthOffset)..]);
            offset += RecordFixedLength;
            if (offset + length > msg.Length) return false;
            if (type == TypeA && cls == ClassIn && length == IPv4Length)
            {
                addresses.Add(new IPAddress(msg.Slice(offset, IPv4Length)));
                ttl = Math.Min(ttl, CapTtl(recordTtl));
            }
            offset += length;
        }
        answer = new DnsAnswer(addresses, addresses.Count == 0 ? TimeSpan.Zero : TimeSpan.FromSeconds(ttl));
        return true;
    }

    /// <summary>RFC 2181: eine TTL mit gesetztem obersten Bit gilt als 0.</summary>
    private static uint CapTtl(uint ttl) => ttl > int.MaxValue ? 0 : Math.Min(ttl, MaxTtlSeconds);

    /// <summary>Überspringt einen Namen samt Kompressionszeiger; ein Zeiger darf nur auf eine frühere Stelle zeigen.</summary>
    private static bool TrySkipName(ReadOnlySpan<byte> msg, ref int offset)
    {
        while (offset < msg.Length)
        {
            byte length = msg[offset];
            if ((length & PointerMask) == PointerMask)
            {
                if (offset + 2 > msg.Length) return false;
                int target = ((length & PointerOffsetMask) << 8) | msg[offset + 1];
                if (target >= offset) return false;
                offset += 2;
                return true;
            }
            if ((length & PointerMask) != 0) return false;
            offset += 1 + length;
            if (length == 0) return true;
        }
        return false;
    }
}
