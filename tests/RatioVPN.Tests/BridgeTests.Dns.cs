using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using RatioVPN.Core.Bridge;
using RatioVPN.Core.Net;

/// <summary>Port-Regeln zum Mitschreiben: wer wann welche Regel gesetzt und entfernt hat.</summary>
sealed class FakePortRules : IPortRules
{
    public readonly ConcurrentQueue<string> Calls = new();
    public readonly ConcurrentDictionary<(byte Protocol, ushort Port), string> Active = new();
    public volatile bool Allow = true;

    public bool AddPortRule(byte protocol, ushort port, string tunnelId)
    {
        Calls.Enqueue($"+{protocol}:{port}:{tunnelId}");
        if (!Allow) return false;
        Active[(protocol, port)] = tunnelId;
        return true;
    }

    public void RemovePortRule(byte protocol, ushort port)
    {
        Calls.Enqueue($"-{protocol}:{port}");
        Active.TryRemove((protocol, port), out _);
    }

    public bool Saw(string call) => Calls.Contains(call);
}

/// <summary>DNS-Server auf 127.0.0.1 für Tests: beantwortet A-Anfragen aus <see cref="Names"/>, sonst NXDOMAIN.</summary>
sealed class FakeDnsServer : IDisposable
{
    private readonly UdpClient _udp = new(new IPEndPoint(IPAddress.Loopback, 0));
    private int _queries;
    public readonly ConcurrentDictionary<string, IPAddress> Names = new();
    public volatile bool Silent;
    public volatile bool WrongIdFirst;
    public uint Ttl = 60;

    public FakeDnsServer() => _ = Task.Run(LoopAsync);

    public int Port => ((IPEndPoint)_udp.Client.LocalEndPoint!).Port;
    public int Queries => Volatile.Read(ref _queries);

    private async Task LoopAsync()
    {
        while (true)
        {
            UdpReceiveResult received;
            try { received = await _udp.ReceiveAsync(); }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { return; }
            Interlocked.Increment(ref _queries);
            if (Silent || !DnsQuery.TryReadName(received.Buffer, out var name)) continue;
            ushort id = BinaryPrimitives.ReadUInt16BigEndian(received.Buffer);
            var question = received.Buffer.AsSpan(12).ToArray();
            var reply = Names.TryGetValue(name, out var ip) ? BridgeTests.DnsReply(id, question, ip, Ttl) : BridgeTests.DnsReply(id, question, null, Ttl);
            if (WrongIdFirst) await _udp.SendAsync(BridgeTests.DnsReply((ushort)(id ^ 0x5555), question, IPAddress.Parse("6.6.6.6"), Ttl), received.RemoteEndPoint);
            await _udp.SendAsync(reply, received.RemoteEndPoint);
        }
    }

    public void Dispose() => _udp.Dispose();
}

static partial class BridgeTests
{
    /// <summary>Antwort mit der Frage und (falls ip gesetzt) einem A-Eintrag, dessen Name per Kompressionszeiger auf die Frage zeigt.</summary>
    public static byte[] DnsReply(ushort id, byte[] question, IPAddress? ip, uint ttl)
    {
        var b = new List<byte>();
        b.AddRange(new byte[] { (byte)(id >> 8), (byte)id, 0x81, ip == null ? (byte)0x83 : (byte)0x80, 0, 1, 0, ip == null ? (byte)0 : (byte)1, 0, 0, 0, 0 });
        b.AddRange(question);
        if (ip != null) b.AddRange(Record(new byte[] { 0xC0, 0x0C }, 1, ttl, ip.GetAddressBytes()));
        return b.ToArray();
    }

    static byte[] Record(byte[] name, ushort type, uint ttl, byte[] data)
    {
        var r = new byte[name.Length + 10 + data.Length];
        name.CopyTo(r, 0);
        BinaryPrimitives.WriteUInt16BigEndian(r.AsSpan(name.Length), type);
        BinaryPrimitives.WriteUInt16BigEndian(r.AsSpan(name.Length + 2), 1);
        BinaryPrimitives.WriteUInt32BigEndian(r.AsSpan(name.Length + 4), ttl);
        BinaryPrimitives.WriteUInt16BigEndian(r.AsSpan(name.Length + 8), (ushort)data.Length);
        data.CopyTo(r, name.Length + 10);
        return r;
    }

    static byte[] Labels(string name)
    {
        var b = new List<byte>();
        foreach (var label in name.Split('.'))
        {
            b.Add((byte)label.Length);
            b.AddRange(Encoding.ASCII.GetBytes(label));
        }
        b.Add(0);
        return b.ToArray();
    }

    // ------------------------------------------------------------ DNS-Antworten lesen
    static void DnsParsing(Checker Check)
    {
        Console.WriteLine("Konsole – DNS-Anfragen und -Antworten:");
        var query = TunnelDns.BuildQuery("www.example.com", 0xBEEF);
        bool header = BinaryPrimitives.ReadUInt16BigEndian(query) == 0xBEEF && BinaryPrimitives.ReadUInt16BigEndian(query.AsSpan(2)) == 0x0100
                      && BinaryPrimitives.ReadUInt16BigEndian(query.AsSpan(4)) == 1 && BinaryPrimitives.ReadUInt16BigEndian(query.AsSpan(6)) == 0;
        Check("A-Anfrage: ID, Rekursionswunsch, eine Frage", header);
        Check("A-Anfrage: Name in Labels, Typ A, Klasse IN",
            query.AsSpan(12).SequenceEqual(Labels("www.example.com").Concat(new byte[] { 0, 1, 0, 1 }).ToArray())
            && DnsQuery.TryReadName(query, out var qn) && qn == "www.example.com");
        Check("Ungültige Namen werden nicht gefragt",
            !TunnelDns.IsValidName("") && !TunnelDns.IsValidName("a..b") && !TunnelDns.IsValidName(new string('a', 64) + ".com")
            && !TunnelDns.IsValidName(string.Join('.', Enumerable.Repeat(new string('a', 60), 5))) && !TunnelDns.IsValidName("ex ample.com")
            && TunnelDns.IsValidName("_dmarc.example-1.com") && TunnelDns.IsValidName(new string('a', 63) + ".de"));

        // www.example.com CNAME example.com, example.com A ×2, dazwischen ein AAAA-Eintrag
        var question = Labels("www.example.com").Concat(new byte[] { 0, 1, 0, 1 }).ToArray();
        var msg = new List<byte> { 0xBE, 0xEF, 0x81, 0x80, 0, 1, 0, 4, 0, 0, 0, 0 };
        msg.AddRange(question);
        int exampleAt = 12 + 4; // „example.com“ innerhalb von „www.example.com“
        msg.AddRange(Record(new byte[] { 0xC0, 0x0C }, 5, 3600, new byte[] { 0xC0, (byte)exampleAt }));
        msg.AddRange(Record(new byte[] { 0xC0, (byte)exampleAt }, 1, 3600, new byte[] { 93, 184, 216, 34 }));
        msg.AddRange(Record(new byte[] { 0xC0, (byte)exampleAt }, 28, 60, new byte[16]));
        msg.AddRange(Record(new byte[] { 0xC0, (byte)exampleAt }, 1, 120, new byte[] { 93, 184, 216, 35 }));
        var answer = msg.ToArray();
        bool ok = TunnelDns.TryParseAnswer(answer, 0xBEEF, out var a);
        Check("A-Einträge hinter CNAME mit Namenskompression", ok && a.Addresses.Count == 2 && a.Addresses[0].Equals(IPAddress.Parse("93.184.216.34"))
            && a.Addresses[1].Equals(IPAddress.Parse("93.184.216.35")), string.Join(",", a.Addresses ?? Array.Empty<IPAddress>()));
        Check("TTL = kleinste der A-Einträge", ok && a.Ttl == TimeSpan.FromSeconds(120), $"{a.Ttl}");
        Check("Antwort mit fremder ID wird ignoriert", !TunnelDns.TryParseAnswer(answer, 0xBEEE, out _));
        var notReply = (byte[])answer.Clone();
        notReply[2] &= 0x7F;
        Check("Anfrage statt Antwort wird ignoriert", !TunnelDns.TryParseAnswer(notReply, 0xBEEF, out _));
        Check("Abgeschnittene Antwort wird ignoriert", !TunnelDns.TryParseAnswer(answer[..^3], 0xBEEF, out _));
        var forward = (byte[])answer.Clone();
        forward[12 + question.Length + 1] = 0xF0;
        Check("Zeiger auf eine spätere Stelle (Schleifengefahr) wird abgelehnt", !TunnelDns.TryParseAnswer(forward, 0xBEEF, out _));

        var nx = DnsReply(0x1234, question, null, 60);
        Check("NXDOMAIN → leer", TunnelDns.TryParseAnswer(nx, 0x1234, out var n) && n.Addresses.Count == 0);
        Check("TTL wird auf 300 s begrenzt", TunnelDns.TryParseAnswer(DnsReply(1, question, IPAddress.Parse("1.2.3.4"), 86_400), 1, out var capped)
            && capped.Ttl == TimeSpan.FromSeconds(TunnelDns.MaxTtlSeconds), $"{capped.Ttl}");
        Check("TTL mit oberstem Bit gilt als 0", TunnelDns.TryParseAnswer(DnsReply(1, question, IPAddress.Parse("1.2.3.4"), 0x8000_0000), 1, out var zero)
            && zero.Ttl == TimeSpan.Zero && zero.Addresses.Count == 1);
    }

    // ------------------------------------------------------------ Auflösen über den Tunnel
    static async Task DnsResolver(Checker Check)
    {
        Console.WriteLine("Konsole – Namen über den Tunnel auflösen:");
        using var server = new FakeDnsServer();
        server.Names["echo.test"] = IPAddress.Parse("10.9.8.7");
        var rules = new FakePortRules();
        long now = 1_000_000;
        var dns = new TunnelDns(rules, id => id == "ohne" ? null : IPAddress.Loopback) { ServerPort = server.Port, AttemptTimeout = TimeSpan.FromMilliseconds(300) };
        dns.Ticks = () => now;

        var r = await dns.ResolveAsync("de", "Echo.Test.", CancellationToken.None);
        Check("Name wird über den DNS-Server des Tunnels aufgelöst", r.Count == 1 && r[0].Equals(IPAddress.Parse("10.9.8.7")), string.Join(",", r));
        var udp = rules.Calls.FirstOrDefault(c => c.StartsWith("+17:"));
        Check("UDP-Port der Anfrage bekommt vorher eine Port-Regel auf den Tunnel", udp != null && udp.EndsWith(":de"), udp);
        Check("… und sie wird danach wieder entfernt", udp != null && rules.Saw("-" + udp[1..udp.LastIndexOf(':')]) && rules.Active.IsEmpty);

        int queries = server.Queries;
        r = await dns.ResolveAsync("de", "echo.test", CancellationToken.None);
        Check("Zweite Anfrage kommt aus dem Zwischenspeicher", r.Count == 1 && server.Queries == queries);
        r = await dns.ResolveAsync("nl", "echo.test", CancellationToken.None);
        Check("Zwischenspeicher gilt je Tunnel", r.Count == 1 && server.Queries == queries + 1);
        now += 61_000;
        r = await dns.ResolveAsync("de", "echo.test", CancellationToken.None);
        Check("Nach Ablauf der TTL wird neu gefragt", r.Count == 1 && server.Queries == queries + 2);

        server.WrongIdFirst = true;
        server.Names["zwei.echo.test"] = IPAddress.Parse("10.1.1.1");
        r = await dns.ResolveAsync("de", "zwei.echo.test", CancellationToken.None);
        Check("Antwort mit falscher ID wird übergangen, die richtige zählt", r.Count == 1 && r[0].Equals(IPAddress.Parse("10.1.1.1")), string.Join(",", r));
        server.WrongIdFirst = false;

        r = await dns.ResolveAsync("de", "gibt-es-nicht.test", CancellationToken.None);
        Check("NXDOMAIN → keine Adresse", r.Count == 0);

        queries = server.Queries;
        r = await dns.ResolveAsync("de", "93.184.216.34", CancellationToken.None);
        Check("IPv4-Adresse als Name braucht kein DNS", r.Count == 1 && r[0].Equals(IPAddress.Parse("93.184.216.34")) && server.Queries == queries);
        r = await dns.ResolveAsync("de", "1.2", CancellationToken.None);
        Check("Kurzform „1.2“ gilt nicht als Adresse", server.Queries == queries + 1 && r.Count == 0);

        queries = server.Queries;
        r = await dns.ResolveAsync("ohne", "echo.test", CancellationToken.None);
        Check("Tunnel ohne DNS-Server → keine Adresse, keine Anfrage", r.Count == 0 && server.Queries == queries);
        rules.Allow = false;
        r = await dns.ResolveAsync("de", "neu.echo.test", CancellationToken.None);
        Check("Port-Regel abgelehnt → keine Anfrage (nie am Tunnel vorbei)", r.Count == 0 && server.Queries == queries);
        rules.Allow = true;
        r = await dns.ResolveAsync("de", new string('a', 64) + ".test", CancellationToken.None);
        Check("Zu langes Label → keine Anfrage", r.Count == 0 && server.Queries == queries);

        server.Silent = true;
        r = await dns.ResolveAsync("de", "still.echo.test", CancellationToken.None);
        Check("Keine Antwort → zwei Versuche, dann leer", r.Count == 0 && server.Queries == queries + 2, $"{server.Queries - queries}");
        Check("Alle Port-Regeln sind wieder weg", rules.Active.IsEmpty);
    }
}
