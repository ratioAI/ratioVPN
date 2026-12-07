using System.Buffers.Binary;
using System.Net;
using System.Text;
using RatioVPN.Core.Crypto;
using RatioVPN.Core.Net;
using RatioVPN.Core.Routing;
using RatioVPN.Core.WireGuard;

static partial class DnsTests
{
    public static string DnsConf(string dnsLine = "DNS = 10.2.0.1\n", string allowed = "0.0.0.0/0", string endpoint = "127.0.0.1:9") =>
        $"[Interface]\nPrivateKey = {Convert.ToBase64String(X25519.GeneratePrivateKey())}\nAddress = 10.2.0.2/32\n{dnsLine}" +
        $"[Peer]\nPublicKey = {Convert.ToBase64String(X25519.PublicKey(X25519.GeneratePrivateKey()))}\nAllowedIPs = {allowed}\nEndpoint = {endpoint}\n";

    /// <summary>Minimales TCP-Paket (IPv4, 20 Byte Kopf) mit gültigen Prüfsummen.</summary>
    public static byte[] TcpV4(uint src, uint dst, ushort sp, ushort dp, byte flags)
    {
        var p = new byte[40];
        p[0] = 0x45; BinaryPrimitives.WriteUInt16BigEndian(p.AsSpan(2), 40); p[8] = 64; p[9] = IpProto.Tcp;
        BinaryPrimitives.WriteUInt32BigEndian(p.AsSpan(12), src); BinaryPrimitives.WriteUInt32BigEndian(p.AsSpan(16), dst);
        BinaryPrimitives.WriteUInt16BigEndian(p.AsSpan(20), sp); BinaryPrimitives.WriteUInt16BigEndian(p.AsSpan(22), dp);
        p[32] = 0x50; p[33] = flags; BinaryPrimitives.WriteUInt16BigEndian(p.AsSpan(34), 64240);
        IpPacket.FixChecksumsV4(p);
        return p;
    }

    static void Rx(WgTunnel t, byte[] pkt)
    {
        var buf = new byte[65536];
        pkt.CopyTo(buf, 0);
        t.RaisePacketReceivedForTest(buf, pkt.Length);
    }

    public static void Engine(CheckFn Check)
    {
        Console.WriteLine("DNS durch den Tunnel (Engine):");
        var lookup = new FakeLookup();
        var inj = new FakeInjector();
        var eng = new RoutingEngine(lookup, inj);
        var t = new WgTunnel("dns1", "NL", WgConfig.Parse(DnsConf()));
        eng.AddTunnel(t);
        t.Start();
        var sent = new List<byte[]>();
        eng.TunnelSendHook = (_, p) => { lock (sent) sent.Add(p); };
        long now = 1_000_000;
        eng.Ticks = () => now;
        uint lan = Ip("192.168.1.50"), router = Ip("192.168.1.1"), dnsSrv = Ip("10.2.0.1"), tunAddr = Ip("10.2.0.2");
        eng.DnsServicePid = 900;
        eng.SetDnsRoute("dns1", dnsSrv);
        byte[] Last() { lock (sent) return sent[^1]; }
        int SentCount() { lock (sent) return sent.Count; }
        void Drain() { while (inj.Packets.TryTake(out _)) { } }

        // v4-Anfrage an den Router
        lookup.Ports[(IpProto.Udp, 51000)] = 900;
        var q = DnsQ("netflix.com");
        var v = eng.HandleOutbound(IpPacket.BuildUdpV4(lan, router, 51000, 53, q), 7, 3);
        bool fwdOk = v == OutboundVerdict.Tunneled && IpPacket.TryParse(Last(), out var fi) && fi.Version == 4 && fi.SrcV4 == tunAddr
                     && fi.DstV4 == dnsSrv && fi.DstPort == 53 && Last().AsSpan(28).SequenceEqual(q) && IpPacket.VerifyChecksumsV4(Last());
        Check("DNS-Anfrage von Windows geht neu gebaut an den DNS-Server des Tunnels", fwdOk, $"{v}");
        Check("Weitergeleitete Anfragen werden gezählt", eng.DnsForwarded == 1, $"{eng.DnsForwarded}");
        IpPacket.TryParse(Last(), out fi);
        var answer = Encoding.ASCII.GetBytes("ANTWORT");
        Rx(t, IpPacket.BuildUdpV4(dnsSrv, tunAddr, 53, fi.SrcPort, answer));
        bool got = inj.Packets.TryTake(out var back, 1000);
        bool backOk = got && IpPacket.TryParse(back.Packet, out var bi) && bi.SrcV4 == router && bi.SrcPort == 53 && bi.DstV4 == lan
                      && bi.DstPort == 51000 && back.IfIdx == 7 && back.SubIfIdx == 3 && IpPacket.VerifyChecksumsV4(back.Packet)
                      && back.Packet.AsSpan(28).SequenceEqual(answer);
        Check("Antwort kommt mit der Router-Adresse zurück", backOk);

        // v6-Anfrage an den Router (link-local)
        lookup.Ports[(IpProto.Udp, 51001)] = 900;
        v = eng.HandleOutbound(UdpV6("fe80::1", 51001, "fe80::2", 53, DnsQ("example.org")), 7, 3);
        bool v6Fwd = v == OutboundVerdict.Tunneled && Last()[0] == 0x45 && IpPacket.TryParse(Last(), out fi) && fi.DstV4 == dnsSrv;
        Check("IPv6-Anfrage geht als IPv4 in den Tunnel", v6Fwd, $"{v}");
        Rx(t, IpPacket.BuildUdpV4(dnsSrv, tunAddr, 53, fi.SrcPort, answer));
        got = inj.Packets.TryTake(out back, 1000);
        bool v6Back = got && back.Packet[0] == 0x60 && new IPAddress(back.Packet.AsSpan(8, 16)).Equals(IPAddress.Parse("fe80::2"))
                      && new IPAddress(back.Packet.AsSpan(24, 16)).Equals(IPAddress.Parse("fe80::1"))
                      && BinaryPrimitives.ReadUInt16BigEndian(back.Packet.AsSpan(42)) == 51001 && IpPacket.VerifyUdpChecksumV6(back.Packet);
        Check("Antwort auf IPv6-Anfrage kommt als IPv6 zurück", v6Back);

        // Lokale und unlesbare Namen
        lookup.Ports[(IpProto.Udp, 51003)] = 900;
        Check("fritz.box bleibt direkt", eng.HandleOutbound(IpPacket.BuildUdpV4(lan, router, 51003, 53, DnsQ("fritz.box")), 7, 3) == OutboundVerdict.Pass);
        var ptr = new byte[] { 0x12, 0x34, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0xC0, 0x0C, 0, 1, 0, 1 };
        Check("Unlesbare Anfrage bleibt direkt", eng.HandleOutbound(IpPacket.BuildUdpV4(lan, router, 51003, 53, ptr), 7, 3) == OutboundVerdict.Pass);
        eng.SetDnsDirectNames(new[] { "firma.example" });
        Check("Name mit Adapter-Suffix bleibt direkt", eng.HandleOutbound(IpPacket.BuildUdpV4(lan, router, 51003, 53, DnsQ("pc.firma.example")), 7, 3) == OutboundVerdict.Pass);

        // Andere Programme (z. B. Chrome mit eigenem Resolver) fragen den Router selbst
        lookup.Ports[(IpProto.Udp, 51002)] = 901;
        lookup.Exe[901] = @"C:\Chrome\chrome.exe";
        v = eng.HandleOutbound(IpPacket.BuildUdpV4(lan, router, 51002, 53, q), 7, 3);
        Check("Eigene DNS-Anfrage eines Programms ohne Regel geht über den DNS-Tunnel",
            v == OutboundVerdict.Tunneled && IpPacket.TryParse(Last(), out fi) && fi.DstV4 == dnsSrv, $"{v}");
        IpPacket.TryParse(Last(), out fi);
        Drain();
        Rx(t, IpPacket.BuildUdpV4(dnsSrv, tunAddr, 53, fi.SrcPort, answer));
        got = inj.Packets.TryTake(out back, 1000);
        Check("… und die Antwort kommt beim Programm an", got && IpPacket.TryParse(back.Packet, out bi) && bi.DstPort == 51002 && bi.SrcV4 == router);

        var t2 = new WgTunnel("dns2", "IN", WgConfig.Parse(DnsConf("DNS = 10.64.0.1\n")));
        eng.AddTunnel(t2);
        t2.Start();
        eng.SetRules(new[] { new KeyValuePair<string, string>(@"C:\Chrome\chrome.exe", "dns2") });
        eng.SetDnsServers(new Dictionary<string, uint> { ["dns1"] = dnsSrv, ["dns2"] = Ip("10.64.0.1") });
        WgTunnel? sentVia = null;
        eng.TunnelSendHook = (tt, p) => { sentVia = tt; lock (sent) sent.Add(p); };
        v = eng.HandleOutbound(IpPacket.BuildUdpV4(lan, router, 51002, 53, q), 7, 3);
        Check("Programm mit VPN-Regel fragt über seinen eigenen Tunnel und dessen DNS-Server",
            v == OutboundVerdict.Tunneled && sentVia == t2 && IpPacket.TryParse(Last(), out fi) && fi.DstV4 == Ip("10.64.0.1"), $"{v} {sentVia?.Id}");
        eng.SetDnsServers(new Dictionary<string, uint> { ["dns1"] = dnsSrv });
        v = eng.HandleOutbound(IpPacket.BuildUdpV4(lan, router, 51002, 53, q), 7, 3);
        Check("Tunnel des Programms ohne geeigneten DNS-Server → DNS-Tunnel", v == OutboundVerdict.Tunneled && sentVia == t, sentVia?.Id);
        eng.SetDnsServers(new Dictionary<string, uint> { ["dns1"] = dnsSrv, ["dns2"] = Ip("10.64.0.1") });
        eng.SetRules(new[] { new KeyValuePair<string, string>(@"C:\Chrome\chrome.exe", RoutingEngine.BlockRule) });
        Check("Blockiertes Programm: DNS wird nicht umgeleitet", eng.HandleOutbound(IpPacket.BuildUdpV4(lan, Ip("8.8.8.8"), 51002, 53, q), 7, 3) == OutboundVerdict.Drop);
        eng.SetRules(Array.Empty<KeyValuePair<string, string>>());
        lookup.Ports[(IpProto.Udp, 51004)] = eng.OwnPid;
        Check("Eigene Anfragen der App bleiben direkt", eng.HandleOutbound(IpPacket.BuildUdpV4(lan, router, 51004, 53, q), 7, 3) == OutboundVerdict.Pass);
        t2.Stop();
        eng.TunnelSendHook = (_, p) => { lock (sent) sent.Add(p); };
        eng.DnsServicePid = 0;
        Check("Dnscache-PID unbekannt → Anfrage wird wie jede andere umgeleitet", eng.HandleOutbound(IpPacket.BuildUdpV4(lan, router, 51000, 53, q), 7, 3) == OutboundVerdict.Tunneled);
        eng.DnsServicePid = 900;
        int before = SentCount();
        eng.SetDnsRoute(null, 0);
        Check("Kein DNS-Tunnel → direkt", eng.HandleOutbound(IpPacket.BuildUdpV4(lan, router, 51000, 53, q), 7, 3) == OutboundVerdict.Pass && eng.DnsRouteTunnel == null);
        eng.SetDnsRoute("dns1", dnsSrv);
        eng.SetTunnelEnabled("dns1", false);
        Check("Getrennter DNS-Tunnel → direkt", eng.HandleOutbound(IpPacket.BuildUdpV4(lan, router, 51000, 53, q), 7, 3) == OutboundVerdict.Pass);
        eng.SetTunnelEnabled("dns1", true);
        Check("Dabei wurde nichts in den Tunnel geschickt", SentCount() == before);

        // TCP
        lookup.Ports[(IpProto.Tcp, 51010)] = 900;
        v = eng.HandleOutbound(TcpV4(lan, router, 51010, 53, TcpFlags.Syn), 7, 3);
        bool tcpFwd = v == OutboundVerdict.Tunneled && IpPacket.TryParse(Last(), out fi) && fi.Protocol == IpProto.Tcp && fi.DstV4 == dnsSrv
                      && fi.DstPort == 53 && fi.SrcV4 == tunAddr && IpPacket.VerifyChecksumsV4(Last());
        Check("TCP-DNS (IPv4) geht mit neuem Ziel in den Tunnel", tcpFwd, $"{v}");
        Drain();
        Rx(t, TcpV4(dnsSrv, tunAddr, 53, fi.SrcPort, TcpFlags.Syn | TcpFlags.Ack));
        got = inj.Packets.TryTake(out back, 1000);
        Check("TCP-Antwort kommt mit der Router-Adresse zurück",
            got && IpPacket.TryParse(back.Packet, out bi) && bi.SrcV4 == router && bi.DstV4 == lan && bi.DstPort == 51010 && IpPacket.VerifyChecksumsV4(back.Packet));
        lookup.Ports[(IpProto.Tcp, 51011)] = 900;
        var tcp6 = new byte[60];
        tcp6[0] = 0x60; BinaryPrimitives.WriteUInt16BigEndian(tcp6.AsSpan(4), 20); tcp6[6] = IpProto.Tcp;
        BinaryPrimitives.WriteUInt16BigEndian(tcp6.AsSpan(40), 51011); BinaryPrimitives.WriteUInt16BigEndian(tcp6.AsSpan(42), 53);
        tcp6[52] = 0x50; tcp6[53] = TcpFlags.Syn;
        Check("TCP-DNS über IPv6 wird verworfen", eng.HandleOutbound(tcp6, 7, 3) == OutboundVerdict.Drop);

        // Fremde Antworten
        Drain();
        Rx(t, IpPacket.BuildUdpV4(dnsSrv, tunAddr, 53, 60001, answer));
        Check("Fremde DNS-Antwort wird nicht eingespeist", !inj.Packets.TryTake(out _, 200));

        // Gesundheit
        now += 10_100; // offene Anfragen aus den Tests oben verfallen lassen
        eng.DnsUnansweredStreak("dns1");
        eng.ResetDnsHealth("dns1");
        for (ushort p = 51020; p < 51023; p++)
        {
            lookup.Ports[(IpProto.Udp, p)] = 900;
            eng.HandleOutbound(IpPacket.BuildUdpV4(lan, router, p, 53, q), 7, 3);
        }
        Check("Vor Ablauf zählt nichts als unbeantwortet", eng.DnsUnansweredStreak("dns1") == 0);
        now += 3100;
        Check("Drei Anfragen ohne Antwort nach 3 s", eng.DnsUnansweredStreak("dns1") == 3, $"{eng.DnsUnansweredStreak("dns1")}");
        Check("Keine Doppelzählung", eng.DnsUnansweredStreak("dns1") == 3);
        lookup.Ports[(IpProto.Udp, 51023)] = 900;
        eng.HandleOutbound(IpPacket.BuildUdpV4(lan, router, 51023, 53, q), 7, 3);
        IpPacket.TryParse(Last(), out fi);
        Rx(t, IpPacket.BuildUdpV4(dnsSrv, tunAddr, 53, fi.SrcPort, answer));
        Check("Eine Antwort setzt den Zähler zurück", eng.DnsUnansweredStreak("dns1") == 0);
        eng.HandleOutbound(IpPacket.BuildUdpV4(lan, router, 51023, 53, q), 7, 3);
        IpPacket.TryParse(Last(), out fi);
        now += 11_000;
        eng.DnsUnansweredStreak("dns1");
        Drain();
        Rx(t, IpPacket.BuildUdpV4(dnsSrv, tunAddr, 53, fi.SrcPort, answer));
        Check("Nach 10 s verfällt der Eintrag (späte Antwort wird ignoriert)", !inj.Packets.TryTake(out _, 200));
        eng.ResetDnsHealth("dns1");
        Check("Gesundheit zurücksetzen", eng.DnsUnansweredStreak("dns1") == 0);

        t.Stop();
        Check("Gestoppter DNS-Tunnel → direkt", eng.HandleOutbound(IpPacket.BuildUdpV4(lan, router, 51000, 53, q), 7, 3) == OutboundVerdict.Pass);
        eng.Dispose();
    }
}
