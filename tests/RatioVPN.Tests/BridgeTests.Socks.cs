using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using RatioVPN.Core.Bridge;
using RatioVPN.Core.Net;

/// <summary>Echo-Server auf 127.0.0.1; meldet beim Annehmen den Port der Gegenseite und zählt abgebrochene Verbindungen (RST).</summary>
sealed class EchoServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly Action<int> _onAccept;
    private int _accepted;
    private int _resets;

    public EchoServer(Action<int> onAccept)
    {
        _onAccept = onAccept;
        _listener.Start();
        _ = Task.Run(LoopAsync);
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
    public int Accepted => Volatile.Read(ref _accepted);
    public int Resets => Volatile.Read(ref _resets);

    private async Task LoopAsync()
    {
        while (true)
        {
            Socket s;
            try { s = await _listener.AcceptSocketAsync(); }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { return; }
            Interlocked.Increment(ref _accepted);
            _onAccept(((IPEndPoint)s.RemoteEndPoint!).Port);
            _ = Task.Run(async () =>
            {
                using (s)
                {
                    var buf = new byte[4096];
                    try
                    {
                        int n;
                        while ((n = await s.ReceiveAsync(buf)) > 0) await s.SendAsync(buf.AsMemory(0, n));
                    }
                    catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionReset)
                    {
                        Interlocked.Increment(ref _resets);
                    }
                    catch (SocketException) { }
                }
            });
        }
    }

    public void Dispose() => _listener.Stop();
}

static partial class BridgeTests
{
    static readonly byte[] Greeting = { 5, 1, 0 };

    static byte[] ConnectDomain(string host, int port, byte command = 1)
    {
        var name = Encoding.ASCII.GetBytes(host);
        return new byte[] { 5, command, 0, 3, (byte)name.Length }.Concat(name).Concat(new[] { (byte)(port >> 8), (byte)port }).ToArray();
    }

    static byte[] ConnectIPv4(IPAddress ip, int port, byte command = 1) =>
        new byte[] { 5, command, 0, 1 }.Concat(ip.GetAddressBytes()).Concat(new[] { (byte)(port >> 8), (byte)port }).ToArray();

    /// <summary>Liest bis zu n Byte (weniger, wenn die Gegenseite schließt oder 5 s nichts kommt).</summary>
    static async Task<byte[]> ReadAsync(Socket s, int n)
    {
        var buf = new byte[n];
        int got = 0;
        using var cts = new CancellationTokenSource(5000);
        try
        {
            while (got < n)
            {
                int r = await s.ReceiveAsync(buf.AsMemory(got), SocketFlags.None, cts.Token);
                if (r == 0) break;
                got += r;
            }
        }
        catch (OperationCanceledException) { }
        catch (SocketException) { }
        return buf[..got];
    }

    static async Task<Socket> OpenAsync(int port)
    {
        var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await s.ConnectAsync(IPAddress.Loopback, port);
        return s;
    }

    /// <summary>Begrüßung ohne Anmeldung, dann die Anfrage; liefert die 10 Byte Antwort (leer, wenn geschlossen).</summary>
    static async Task<(Socket Socket, byte[] Reply)> SocksAsync(int port, byte[] request)
    {
        var s = await OpenAsync(port);
        await s.SendAsync(Greeting);
        var method = await ReadAsync(s, 2);
        if (!method.SequenceEqual(new byte[] { 5, 0 })) return (s, Array.Empty<byte>());
        await s.SendAsync(request);
        return (s, await ReadAsync(s, 10));
    }

    static async Task<bool> WaitForAsync(Func<bool> condition, int ms)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (!condition())
        {
            if (DateTime.UtcNow > until) return false;
            await Task.Delay(20);
        }
        return true;
    }

    // ------------------------------------------------------------ SOCKS5-Nachrichten
    static void Socks5Messages(Checker Check)
    {
        Console.WriteLine("Konsole – SOCKS5-Nachrichten (RFC 1928):");
        Check("Begrüßung mit „ohne Anmeldung“ → 0x00",
            Socks5Handshake.ParseGreeting(new byte[] { 5, 2, 2, 0 }, out var used, out var method) == Socks5ParseStatus.Ok && method == 0 && used == 4);
        Check("Begrüßung nur mit Benutzer/Passwort → 0xFF",
            Socks5Handshake.ParseGreeting(new byte[] { 5, 1, 2 }, out _, out method) == Socks5ParseStatus.Ok && method == 0xFF);
        Check("Begrüßung ohne Methoden → 0xFF",
            Socks5Handshake.ParseGreeting(new byte[] { 5, 0 }, out _, out method) == Socks5ParseStatus.Ok && method == 0xFF);
        Check("Begrüßung unvollständig → warten",
            Socks5Handshake.ParseGreeting(new byte[] { 5, 2, 0 }, out _, out _) == Socks5ParseStatus.NeedMore
            && Socks5Handshake.ParseGreeting(new byte[] { 5 }, out _, out _) == Socks5ParseStatus.NeedMore);
        Check("Begrüßung mit falscher Version → schließen",
            Socks5Handshake.ParseGreeting(new byte[] { 4, 1, 0 }, out _, out _) == Socks5ParseStatus.Invalid
            && Socks5Handshake.ParseGreeting(new byte[] { 0x16 }, out _, out _) == Socks5ParseStatus.Invalid);
        Check("Methodenantwort", Socks5Handshake.MethodReply(0).SequenceEqual(new byte[] { 5, 0 }));

        var ipv4 = ConnectIPv4(IPAddress.Parse("93.184.216.34"), 443);
        Check("CONNECT an IPv4-Adresse",
            Socks5Handshake.ParseRequest(ipv4, out used, out var req, out _) == Socks5ParseStatus.Ok && used == 10
            && req!.Address!.Equals(IPAddress.Parse("93.184.216.34")) && req.Host == null && req.Port == 443);
        var domain = ConnectDomain("www.Example-1.com", 80);
        Check("CONNECT an Hostnamen",
            Socks5Handshake.ParseRequest(domain.Concat(new byte[] { 1, 2 }).ToArray(), out used, out req, out _) == Socks5ParseStatus.Ok
            && used == domain.Length && req!.Host == "www.Example-1.com" && req.Address == null && req.Port == 80);
        Check("CONNECT unvollständig → warten",
            Socks5Handshake.ParseRequest(domain[..^1], out _, out _, out _) == Socks5ParseStatus.NeedMore
            && Socks5Handshake.ParseRequest(ipv4[..5], out _, out _, out _) == Socks5ParseStatus.NeedMore);
        var ipv6 = new byte[] { 5, 1, 0, 4 }.Concat(new byte[16]).Concat(new byte[] { 0, 80 }).ToArray();
        Check("IPv6-Ziel → 0x08", Socks5Handshake.ParseRequest(ipv6, out _, out _, out var code) == Socks5ParseStatus.Invalid
            && code == Socks5Reply.AddressTypeNotSupported);
        Check("Unbekannter Adresstyp → 0x08", Socks5Handshake.ParseRequest(new byte[] { 5, 1, 0, 9, 0 }, out _, out _, out code) == Socks5ParseStatus.Invalid
            && code == Socks5Reply.AddressTypeNotSupported);
        Check("BIND → 0x07", Socks5Handshake.ParseRequest(ConnectIPv4(IPAddress.Loopback, 80, 2), out _, out _, out code) == Socks5ParseStatus.Invalid
            && code == Socks5Reply.CommandNotSupported);
        Check("UDP ASSOCIATE → 0x07", Socks5Handshake.ParseRequest(ConnectIPv4(IPAddress.Loopback, 80, 3), out _, out _, out code) == Socks5ParseStatus.Invalid
            && code == Socks5Reply.CommandNotSupported);
        var badVersion = (byte[])ipv4.Clone();
        badVersion[0] = 4;
        Check("Falsche Version in der Anfrage → 0x01", Socks5Handshake.ParseRequest(badVersion, out _, out _, out code) == Socks5ParseStatus.Invalid
            && code == Socks5Reply.GeneralFailure);
        var reserved = (byte[])ipv4.Clone();
        reserved[2] = 1;
        Check("Reserviertes Byte nicht 0 → 0x01", Socks5Handshake.ParseRequest(reserved, out _, out _, out code) == Socks5ParseStatus.Invalid);
        Check("Leerer Hostname → 0x01", Socks5Handshake.ParseRequest(new byte[] { 5, 1, 0, 3, 0, 0, 80 }, out _, out _, out code) == Socks5ParseStatus.Invalid
            && code == Socks5Reply.GeneralFailure);
        bool badChars = new[] { "exa mple.com", "a/b", "ä.de", "evil.com:80", "::1" }
            .All(h => Socks5Handshake.ParseRequest(ConnectDomain(h, 80), out _, out _, out _) == Socks5ParseStatus.Invalid);
        Check("Hostname mit unerlaubten Zeichen → abgelehnt", badChars);
        Check("Zielport 0 → abgelehnt", Socks5Handshake.ParseRequest(ConnectIPv4(IPAddress.Loopback, 0), out _, out _, out _) == Socks5ParseStatus.Invalid);
        var longest = ConnectDomain(new string('a', 255), 443);
        Check("Hostname mit 255 Byte wird gelesen (das DNS lehnt ihn später ab)",
            Socks5Handshake.ParseRequest(longest, out used, out req, out _) == Socks5ParseStatus.Ok && used == 4 + 1 + 255 + 2
            && !TunnelDns.IsValidName(req!.Host!));
        Check("Erfolgsantwort mit BND 0.0.0.0:0", Socks5Handshake.BuildReply(Socks5Reply.Succeeded).SequenceEqual(new byte[] { 5, 0, 0, 1, 0, 0, 0, 0, 0, 0 }));
    }

    // ------------------------------------------------------------ SOCKS5-Proxy Ende zu Ende
    static async Task Socks5EndToEnd(Checker Check)
    {
        Console.WriteLine("Konsole – SOCKS5-Proxy (Ende zu Ende auf 127.0.0.1):");
        using var dnsServer = new FakeDnsServer();
        dnsServer.Names["echo.test"] = IPAddress.Loopback;
        var rules = new FakePortRules();
        var dns = new TunnelDns(rules, _ => IPAddress.Loopback) { ServerPort = dnsServer.Port, AttemptTimeout = TimeSpan.FromSeconds(1) };
        string? tunnel = "de";
        var ruleAtAccept = new ConcurrentQueue<string>();
        using var echo = new EchoServer(port => ruleAtAccept.Enqueue(rules.Active.TryGetValue((IpProto.Tcp, (ushort)port), out var t) ? t : "keine"));
        var proxy = new Socks5Server(rules, dns, () => tunnel) { AllowLoopbackForTest = true, RuleHold = TimeSpan.FromSeconds(2) };
        proxy.Start();
        try
        {
            Check("Proxy lauscht auf 127.0.0.1, Port vom System", proxy.Port > 0);

            var (s, reply) = await SocksAsync(proxy.Port, ConnectDomain("echo.test", echo.Port));
            Check("CONNECT mit Namen: Erfolg", reply.SequenceEqual(Socks5Handshake.BuildReply(Socks5Reply.Succeeded)), Convert.ToHexString(reply));
            await s.SendAsync(Encoding.ASCII.GetBytes("hallo"));
            Check("Daten fließen in beide Richtungen", Encoding.ASCII.GetString(await ReadAsync(s, 5)) == "hallo");
            Check("Port-Regel stand schon beim Verbindungsaufbau, auf dem Tunnel des Landes", ruleAtAccept.TryDequeue(out var at) && at == "de", at);
            Check("Name lief über eine eigene UDP-Port-Regel auf denselben Tunnel",
                rules.Calls.Any(c => c.StartsWith("+17:") && c.EndsWith(":de")) && !rules.Active.Keys.Any(k => k.Protocol == IpProto.Udp));
            var tcpRule = rules.Active.Keys.Single(k => k.Protocol == IpProto.Tcp);
            s.Dispose();
            await WaitForAsync(() => proxy.ClientCount == 0, 2000);
            Check("Nach dem Schließen bleibt die Port-Regel noch stehen", rules.Active.ContainsKey(tcpRule));
            Check("… und fällt erst nach der Haltezeit weg", await WaitForAsync(() => !rules.Active.ContainsKey(tcpRule), 6000));

            (s, reply) = await SocksAsync(proxy.Port, ConnectIPv4(IPAddress.Loopback, echo.Port));
            Check("CONNECT an IPv4-Adresse: Erfolg", reply.Length == 10 && reply[1] == 0);
            s.Dispose();

            (s, reply) = await SocksAsync(proxy.Port, ConnectDomain("unbekannt.test", echo.Port));
            Check("Unbekannter Name → 0x04", reply.Length == 10 && reply[1] == (byte)Socks5Reply.HostUnreachable);
            s.Dispose();

            tunnel = null;
            int accepted = echo.Accepted;
            (s, reply) = await SocksAsync(proxy.Port, ConnectIPv4(IPAddress.Loopback, echo.Port));
            Check("Kein Server des Landes bereit → 0x01", reply.Length == 10 && reply[1] == (byte)Socks5Reply.GeneralFailure && echo.Accepted == accepted);
            s.Dispose();
            tunnel = "de";

            rules.Allow = false;
            (s, reply) = await SocksAsync(proxy.Port, ConnectIPv4(IPAddress.Loopback, echo.Port));
            Check("Port-Regel greift nicht → 0x02, keine Verbindung", reply.Length == 10 && reply[1] == (byte)Socks5Reply.NotAllowed && echo.Accepted == accepted);
            s.Dispose();
            rules.Allow = true;

            var ipv6 = new byte[] { 5, 1, 0, 4 }.Concat(new byte[16]).Concat(new byte[] { 0, 80 }).ToArray();
            (s, reply) = await SocksAsync(proxy.Port, ipv6);
            Check("IPv6-Ziel → 0x08 und Verbindung zu", reply.Length == 10 && reply[1] == 8 && (await ReadAsync(s, 1)).Length == 0);
            s.Dispose();
            (s, reply) = await SocksAsync(proxy.Port, ConnectIPv4(IPAddress.Loopback, echo.Port, 2));
            Check("BIND → 0x07", reply.Length == 10 && reply[1] == 7);
            s.Dispose();

            s = await OpenAsync(proxy.Port);
            await s.SendAsync(new byte[] { 5, 1, 2 });
            Check("Nur Anmeldung angeboten → 0xFF und Verbindung zu", (await ReadAsync(s, 3)).SequenceEqual(new byte[] { 5, 0xFF }));
            s.Dispose();
            s = await OpenAsync(proxy.Port);
            await s.SendAsync(new byte[] { 4, 1, 0, 80, 0, 0, 0, 1 });
            Check("SOCKS4 → Verbindung zu ohne Antwort", (await ReadAsync(s, 1)).Length == 0);
            s.Dispose();

            s = await OpenAsync(proxy.Port);
            await s.SendAsync(Greeting.Concat(ConnectIPv4(IPAddress.Loopback, echo.Port)).Concat(Encoding.UTF8.GetBytes("früh")).ToArray());
            var all = await ReadAsync(s, 2 + 10 + Encoding.UTF8.GetByteCount("früh"));
            Check("Begrüßung, Anfrage und erste Daten in einem Stück", all.Length == 17 && all[3] == 0 && Encoding.UTF8.GetString(all, 12, 5) == "früh");
            s.Dispose();

            var strict = new Socks5Server(rules, dns, () => "de");
            strict.Start();
            (s, reply) = await SocksAsync(strict.Port, ConnectIPv4(IPAddress.Loopback, echo.Port));
            Check("Ziel 127.0.0.1 wird abgelehnt (0x02)", reply.Length == 10 && reply[1] == (byte)Socks5Reply.NotAllowed);
            s.Dispose();
            (s, reply) = await SocksAsync(strict.Port, ConnectIPv4(IPAddress.Parse("224.0.0.1"), 80));
            Check("Multicast-Ziel wird abgelehnt (0x02)", reply.Length == 10 && reply[1] == (byte)Socks5Reply.NotAllowed);
            s.Dispose();
            await strict.DisposeAsync();

            var idle = new List<Socket>();
            for (int i = 0; i < Socks5Server.MaxClients; i++) idle.Add(await OpenAsync(proxy.Port));
            bool full = await WaitForAsync(() => proxy.ClientCount == Socks5Server.MaxClients, 5000);
            var extra = await OpenAsync(proxy.Port);
            Check("Mehr als 256 gleichzeitige Clients → sofort geschlossen", full && (await ReadAsync(extra, 1)).Length == 0, $"{proxy.ClientCount}");
            extra.Dispose();
            foreach (var x in idle) x.Dispose();
            Check("Geschlossene Clients geben ihren Platz frei", await WaitForAsync(() => proxy.ClientCount == 0, 5000), $"{proxy.ClientCount}");

            accepted = echo.Accepted;
            (s, reply) = await SocksAsync(proxy.Port, ConnectIPv4(IPAddress.Loopback, echo.Port));
            await WaitForAsync(() => echo.Accepted > accepted, 2000);
            int resets = echo.Resets;
            await proxy.DisposeAsync();
            Check("Beenden schließt offene Verbindungen", reply.Length == 10 && reply[1] == 0 && (await ReadAsync(s, 1)).Length == 0);
            Check("… zum Ziel mit RST statt FIN (nach dem Beenden bliebe ein FIN unbestätigt)", await WaitForAsync(() => echo.Resets > resets, 2000));
            s.Dispose();
            bool refused;
            try { (await OpenAsync(proxy.Port)).Dispose(); refused = false; }
            catch (SocketException) { refused = true; }
            Check("Beenden schließt den Port", refused);
        }
        finally
        {
            await proxy.DisposeAsync();
        }
    }
}
