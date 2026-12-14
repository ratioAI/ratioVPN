using System.Buffers.Binary;
using RatioVPN.Core;
using RatioVPN.Core.Net;
using RatioVPN.Core.Routing;
using RatioVPN.Core.Settings;
using RatioVPN.Core.WireGuard;

/// <summary>Tests für die Anbindung von Ratio Console (Port-Regeln, SOCKS5-Proxy, DNS durch den Tunnel, Protokoll, Host, Pipe, Takt, Hintergrundmodus).</summary>
static partial class BridgeTests
{
    public static void Run(Checker check)
    {
        void Check(string name, bool ok, string? detail = null) => check(name, ok, detail);
        PortRules(Check);
        PortRuleOnForwardedDnsPort(Check);
        ControllerPortRules(Check);
        Socks5Messages(Check);
        DnsParsing(Check);
        DnsResolver(Check).GetAwaiter().GetResult();
        Socks5EndToEnd(Check).GetAwaiter().GetResult();
        ProtocolParsing(Check).GetAwaiter().GetResult();
        ProtocolOperations(Check).GetAwaiter().GetResult();
        ProtocolEvents(Check).GetAwaiter().GetResult();
        HostChoice(Check);
        HostState(Check).GetAwaiter().GetResult();
        HostWithService(Check).GetAwaiter().GetResult();
        ControllerView(Check);
        Loop(Check).GetAwaiter().GetResult();
        StreamFraming(Check).GetAwaiter().GetResult();
        BackgroundTaskDefinition(Check);
        SettingsLocations(Check);
        SettingsTransfers(Check);
        BackgroundSetupSettings(Check);
        BackgroundTitleRuleBlocks(Check);
    }

    static void Rx(WgTunnel t, byte[] pkt)
    {
        var buf = new byte[65536];
        pkt.CopyTo(buf, 0);
        t.RaisePacketReceivedForTest(buf, pkt.Length);
    }

    /// <summary>Minimales TCP-Paket über IPv6 (Prüfsumme egal, der Weg nach draußen prüft sie nicht).</summary>
    static byte[] TcpV6(ushort srcPort, ushort dstPort)
    {
        var p = new byte[60];
        p[0] = 0x60;
        BinaryPrimitives.WriteUInt16BigEndian(p.AsSpan(4), 20);
        p[6] = IpProto.Tcp;
        p[7] = 64;
        BinaryPrimitives.WriteUInt16BigEndian(p.AsSpan(40), srcPort);
        BinaryPrimitives.WriteUInt16BigEndian(p.AsSpan(42), dstPort);
        p[52] = 0x50;
        p[53] = TcpFlags.Syn;
        return p;
    }

    // ------------------------------------------------------------ Port-Regeln in der Routing-Engine
    static void PortRules(Checker Check)
    {
        Console.WriteLine("Konsole – Port-Regeln in der Routing-Engine:");
        var lookup = new FakeLookup();
        var inj = new FakeInjector();
        var eng = new RoutingEngine(lookup, inj) { KillSwitch = false };
        var de = new WgTunnel("de", "DE", WgConfig.Parse(DnsTests.DnsConf()));
        var nl = new WgTunnel("nl", "NL", WgConfig.Parse(DnsTests.DnsConf("DNS = 10.64.0.1\n")));
        eng.AddTunnel(de);
        eng.AddTunnel(nl);
        de.Start();
        nl.Start();
        WgTunnel? via = null;
        byte[]? sent = null;
        eng.TunnelSendHook = (t, p) => { via = t; sent = p; };
        uint lan = DnsTests.Ip("192.168.1.50"), web = DnsTests.Ip("93.184.216.34"), router = DnsTests.Ip("192.168.1.1");
        const string chrome = @"C:\Chrome\chrome.exe";

        lookup.Ports[(IpProto.Tcp, 40000)] = 4321;
        lookup.Exe[4321] = chrome;
        eng.SetRules(new[] { new KeyValuePair<string, string>(chrome, "nl") });
        eng.SetLocalPortRule(IpProto.Tcp, 40000, "de");
        var v = eng.HandleOutbound(DnsTests.TcpV4(lan, web, 40000, 443, TcpFlags.Syn), 7, 2);
        bool srcOk = sent != null && IpPacket.TryParse(sent, out var si) && si.SrcV4 == de.AddressV4Raw && si.DstV4 == web;
        Check("Port-Regel hat Vorrang vor der Programmregel", v == OutboundVerdict.Tunneled && via == de && srcOk, $"{v} {via?.Id}");
        Check("Port-Regeln werden gezählt", eng.LocalPortRuleCount == 1);

        Rx(de, DnsTests.TcpV4(web, de.AddressV4Raw, 443, 40000, TcpFlags.Syn | TcpFlags.Ack));
        bool back = inj.Packets.TryTake(out var reply, 1000) && IpPacket.TryParse(reply.Packet, out var ri)
                    && ri.DstV4 == lan && ri.SrcV4 == web && ri.DstPort == 40000 && reply.IfIdx == 7 && reply.SubIfIdx == 2
                    && IpPacket.VerifyChecksumsV4(reply.Packet);
        Check("Antwort findet über das NAT zurück", back);

        eng.SetDnsRoute("nl", DnsTests.Ip("10.64.0.1"));
        eng.DnsServicePid = 900;
        lookup.Ports[(IpProto.Udp, 40001)] = 900;
        eng.SetLocalPortRule(IpProto.Udp, 40001, "de");
        long forwarded = eng.DnsForwarded;
        v = eng.HandleOutbound(IpPacket.BuildUdpV4(lan, DnsTests.Ip("10.2.0.1"), 40001, 53, DnsTests.DnsQ("example.org")), 7, 2);
        bool dnsOk = sent != null && IpPacket.TryParse(sent, out var di) && di.DstV4 == DnsTests.Ip("10.2.0.1") && di.SrcV4 == de.AddressV4Raw;
        Check("Port-Regel hat Vorrang vor der DNS-Umleitung (Ziel bleibt, eigener Tunnel)",
            v == OutboundVerdict.Tunneled && via == de && dnsOk && eng.DnsForwarded == forwarded, $"{v} {via?.Id}");

        lookup.Ports[(IpProto.Tcp, 40002)] = eng.OwnPid;
        eng.SetLocalPortRule(IpProto.Tcp, 40002, "de");
        v = eng.HandleOutbound(DnsTests.TcpV4(lan, web, 40002, 443, TcpFlags.Syn), 7, 2);
        Check("Port-Regel gilt auch für Ratio VPN selbst", v == OutboundVerdict.Tunneled && via == de, $"{v}");

        via = null;
        v = eng.HandleOutbound(DnsTests.TcpV4(lan, router, 40002, 80, TcpFlags.Syn), 7, 2);
        Check("Auch Ziele im Heimnetz gehen durch den Tunnel", v == OutboundVerdict.Tunneled && via == de, $"{v}");

        Check("IPv6 von einem Port mit Regel wird verworfen", eng.HandleOutbound(TcpV6(40002, 443), 7, 2) == OutboundVerdict.Drop);

        via = null;
        eng.SetTunnelEnabled("de", false);
        v = eng.HandleOutbound(DnsTests.TcpV4(lan, web, 40002, 443, TcpFlags.Ack), 7, 2);
        Check("Getrennter Tunnel: verworfen, obwohl der Kill-Switch aus ist", v == OutboundVerdict.Drop && via == null, $"{v}");
        eng.SetTunnelEnabled("de", true);
        de.Stop();
        v = eng.HandleOutbound(DnsTests.TcpV4(lan, web, 40002, 443, TcpFlags.Ack), 7, 2);
        Check("Gestoppter Tunnel: verworfen, obwohl der Kill-Switch aus ist", v == OutboundVerdict.Drop && via == null, $"{v}");
        eng.SetLocalPortRule(IpProto.Tcp, 40003, "fehlt");
        v = eng.HandleOutbound(DnsTests.TcpV4(lan, web, 40003, 443, TcpFlags.Syn), 7, 2);
        Check("Unbekannter Tunnel: verworfen", v == OutboundVerdict.Drop && via == null, $"{v}");

        var narrow = new WgTunnel("lan", "LAN", WgConfig.Parse(DnsTests.DnsConf(allowed: "10.0.0.0/8")));
        eng.AddTunnel(narrow);
        narrow.Start();
        eng.SetLocalPortRule(IpProto.Tcp, 40004, "lan");
        v = eng.HandleOutbound(DnsTests.TcpV4(lan, web, 40004, 443, TcpFlags.Syn), 7, 2);
        Check("Ziel außerhalb von AllowedIPs: verworfen statt direkt", v == OutboundVerdict.Drop && via == null, $"{v}");
        narrow.Stop();

        de.Start();
        eng.RemoveLocalPortRule(IpProto.Tcp, 40000);
        eng.SetRules(Array.Empty<KeyValuePair<string, string>>());
        v = eng.HandleOutbound(DnsTests.TcpV4(lan, web, 40000, 443, TcpFlags.Syn), 7, 2);
        Check("Regel entfernt → wieder die normalen Regeln (hier direkt)", v == OutboundVerdict.Pass && eng.LocalPortRuleCount == 4, $"{v} {eng.LocalPortRuleCount}");

        eng.RemoveLocalPortRule(IpProto.Udp, 40001);
        while (inj.Packets.TryTake(out _)) { }
        Rx(de, DnsTests.TcpV4(web, de.AddressV4Raw, 443, 40000, TcpFlags.Ack));
        Rx(de, IpPacket.BuildUdpV4(DnsTests.Ip("10.2.0.1"), de.AddressV4Raw, 53, 40001, DnsTests.DnsQ("example.org")));
        Check("Späte Pakete aus dem Tunnel an einen Port ohne Regel werden verworfen statt eingespeist", !inj.Packets.TryTake(out _));
        de.Stop();
        nl.Stop();
        eng.Dispose();
    }

    // ------------------------------------------------------------ Port-Regel auf einem Port der DNS-Weiterleitung
    static void PortRuleOnForwardedDnsPort(Checker Check)
    {
        Console.WriteLine("Konsole – Port-Regel auf einem Port der DNS-Weiterleitung:");
        var lookup = new FakeLookup();
        var inj = new FakeInjector();
        var eng = new RoutingEngine(lookup, inj);
        var de = new WgTunnel("de", "DE", WgConfig.Parse(DnsTests.DnsConf()));
        eng.AddTunnel(de);
        de.Start();
        byte[]? sent = null;
        eng.TunnelSendHook = (_, p) => sent = p;
        uint lan = DnsTests.Ip("192.168.1.50"), router = DnsTests.Ip("192.168.1.1"), server = DnsTests.Ip("10.2.0.1");
        eng.DnsServicePid = 900;
        eng.SetDnsRoute("de", server);

        lookup.Ports[(IpProto.Udp, 51000)] = 900;
        var windowsQuery = DnsTests.DnsQ("example.org");
        eng.HandleOutbound(IpPacket.BuildUdpV4(lan, router, 51000, 53, windowsQuery), 7, 2);
        IpPacket.TryParse(sent, out var forwarded);
        ushort shared = forwarded.SrcPort;
        var proxyQuery = DnsTests.DnsQ("example.com");
        proxyQuery[0] = 0xBE;
        proxyQuery[1] = 0xEF;
        eng.SetLocalPortRule(IpProto.Udp, shared, "de");
        eng.HandleOutbound(IpPacket.BuildUdpV4(lan, server, shared, 53, proxyQuery), 7, 2);

        Rx(de, IpPacket.BuildUdpV4(server, de.AddressV4Raw, 53, shared, DnsTests.DnsReplyTo(proxyQuery)));
        bool toProxy = inj.Packets.TryTake(out var first, 1000) && IpPacket.TryParse(first.Packet, out var fi)
                       && fi.DstPort == shared && fi.SrcV4 == server;
        Check("Antwort mit der ID des Proxys geht an dessen Socket, nicht an Windows", toProxy);
        Rx(de, IpPacket.BuildUdpV4(server, de.AddressV4Raw, 53, shared, DnsTests.DnsReplyTo(windowsQuery)));
        bool toWindows = inj.Packets.TryTake(out var second, 1000) && IpPacket.TryParse(second.Packet, out var si)
                         && si.DstPort == 51000 && si.SrcV4 == router;
        Check("… und die offene Anfrage von Windows bekommt danach ihre eigene Antwort", toWindows);
        de.Stop();
        eng.Dispose();
    }

    // ------------------------------------------------------------ Port-Regeln im VpnController
    static void ControllerPortRules(Checker Check)
    {
        Console.WriteLine("Konsole – Port-Regeln schalten die Paketumleitung:");
        var dir = Path.Combine(Path.GetTempPath(), "ratiovpn-bridge-" + Guid.NewGuid().ToString("N"));
        var cap = new FakeCapture();
        var c = new VpnController(new SettingsStore(Path.Combine(dir, "settings.json")), new PlainProtector(), new FakeLookup(), cap);
        try
        {
            c.Start();
            var t = c.ImportConfig("DE.conf", DnsTests.DnsConf());
            Check("Ohne Regeln läuft keine Umleitung", !cap.IsRunning);

            Check("Port-Regel schaltet die Umleitung mit vollem Filter ein, bevor sie zurückkehrt",
                c.AddPortRule(IpProto.Tcp, 50000, t.Id) && cap.IsRunning && !cap.DnsOnly && c.Engine.LocalPortRuleCount == 1);
            Check("Zweiter Nutzer desselben Ports", c.AddPortRule(IpProto.Tcp, 50000, t.Id));
            c.RemovePortRule(IpProto.Tcp, 50000);
            Check("Regel bleibt, solange noch ein Nutzer sie hält", c.Engine.LocalPortRuleCount == 1 && cap.IsRunning);
            c.RemovePortRule(IpProto.Tcp, 50000);
            Check("Letzter Nutzer weg → Regel und Umleitung aus", c.Engine.LocalPortRuleCount == 0 && !cap.IsRunning);
            c.RemovePortRule(IpProto.Tcp, 50000);
            Check("Doppeltes Freigeben schadet nicht", c.Engine.LocalPortRuleCount == 0);

            c.SetDnsRoute(t.Id, DnsTests.Ip("10.2.0.1"));
            Check("Nur DNS-Tunnel → Umleitung nur für DNS", cap.IsRunning && cap.DnsOnly);
            Check("Port-Regel stellt auf den vollen Filter um", c.AddPortRule(IpProto.Udp, 50001, t.Id) && cap.IsRunning && !cap.DnsOnly);
            c.RemovePortRule(IpProto.Udp, 50001);
            Check("Danach wieder nur DNS", cap.IsRunning && cap.DnsOnly);
            cap.FailNextScope = true;
            Check("Voller Filter lässt sich nicht öffnen → false, keine Regel bleibt stehen",
                !c.AddPortRule(IpProto.Udp, 50001, t.Id) && c.Engine.LocalPortRuleCount == 0 && cap.DnsOnly);
            c.SetDnsRoute(null, 0);

            cap.FailNextStart = true;
            Check("Umleitung lässt sich nicht öffnen → false, keine Regel bleibt stehen",
                !c.AddPortRule(IpProto.Tcp, 50002, t.Id) && c.Engine.LocalPortRuleCount == 0 && !cap.IsRunning);
            Check("Nächster Versuch klappt", c.AddPortRule(IpProto.Tcp, 50002, t.Id) && cap.IsRunning);
            c.RemovePortRule(IpProto.Tcp, 50002);

            var none = new VpnController(new SettingsStore(Path.Combine(dir, "none.json")), new PlainProtector(), new FakeLookup(), null);
            none.Start();
            Check("Ohne Paketumleitung gibt es keine Port-Regel", !none.AddPortRule(IpProto.Tcp, 50003, t.Id) && none.Engine.LocalPortRuleCount == 0);
            none.Dispose();
        }
        finally
        {
            c.Dispose();
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }
}
