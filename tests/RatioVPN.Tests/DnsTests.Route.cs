using RatioVPN.Core;
using RatioVPN.Core.Dns;
using RatioVPN.Core.Net;
using RatioVPN.Core.Routing;
using RatioVPN.Core.Settings;
using RatioVPN.Core.WireGuard;

sealed class FakeDnsSystem : IDnsSystem
{
    public int? Pid = 900;
    public int Flushes;
    public List<string> Suffixes = new();
    public List<System.Net.IPAddress> Servers = new();
    public int SuffixCalls;
    public int NetworkVersion { get; set; }
    public IReadOnlyCollection<System.Net.IPAddress> DirectDnsServers() => Servers;
    public int? DnscachePid() => Pid;
    public void FlushCache() => Flushes++;
    public IReadOnlyCollection<string> AdapterSuffixes() { SuffixCalls++; return Suffixes; }
}

static partial class DnsTests
{
    public static void Route(CheckFn Check)
    {
        Console.WriteLine("DNS-Tunnel wählen:");
        Check("DNS-Server: erste IPv4-Adresse aus DNS =",
            DnsRoute.ServerFor(WgConfig.Parse(DnsConf("DNS = 10.2.0.1, 2001:db8::1, example.com\n"))) == Ip("10.2.0.1"));
        Check("Ohne DNS = → 1.1.1.1", DnsRoute.ServerFor(WgConfig.Parse(DnsConf(""))) == Ip("1.1.1.1"));
        Check("DNS-Server außerhalb von AllowedIPs → ungeeignet", DnsRoute.ServerFor(WgConfig.Parse(DnsConf(allowed: "192.168.0.0/16"))) == null);

        var dir = Path.Combine(Path.GetTempPath(), "ratiovpn-test-" + Guid.NewGuid().ToString("N"));
        var lookup = new FakeLookup();
        var cap = new FakeCapture();
        var c = new VpnController(new SettingsStore(Path.Combine(dir, "settings.json")), new PlainProtector(), lookup, cap);
        c.Start();
        var a = c.ImportConfig("A.conf", DnsConf());
        var b = c.ImportConfig("B.conf", DnsConf("DNS = 10.64.0.1\n"));
        var host = c.ImportConfig("C.conf", DnsConf(endpoint: "nl.example.net:51820"));
        foreach (var t in new[] { a, b }) { t.Start(); t.ForceStateForTest(TunnelState.Connected); }
        var now = new DateTime(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);
        long ticks = 1_000_000;
        c.Engine.Ticks = () => ticks;
        c.Engine.TunnelSendHook = (_, _) => { };
        var ap = new AutoPilot(c, () => now);
        var sys = new FakeDnsSystem();
        var dns = new DnsRoute(c, ap, sys, () => now);
        const string chrome = @"C:\Chrome\chrome.exe";

        c.AssignProgram(chrome, "Chrome", b.Id);
        dns.Step();
        Check("Automatisch: Tunnel in Benutzung wird gewählt", dns.TunnelId == b.Id && c.Engine.DnsRouteTunnel == b.Id, dns.TunnelId);
        Check("Zwischenspeicher wird beim Wechsel geleert", sys.Flushes == 1, $"{sys.Flushes}");
        Check("Dnscache-PID wird übernommen", c.Engine.DnsServicePid == 900);
        Check("Jeder verbundene Tunnel meldet seinen DNS-Server (für Programme mit Regel)",
            c.Engine.DnsServers.Count == 2 && c.Engine.DnsServers[a.Id] == Ip("10.2.0.1") && c.Engine.DnsServers[b.Id] == Ip("10.64.0.1"),
            string.Join(",", c.Engine.DnsServers.Keys));
        dns.Step();
        Check("Ohne Änderung kein erneutes Leeren", sys.Flushes == 1);
        Check("Status nennt den Tunnel", dns.StatusText == "DNS: über B", dns.StatusText);
        ap.ReportPublicIp(b.Id, "2.2.2.2", "NL");
        dns.Step();
        Check("Status nennt das bestätigte Land", dns.StatusText == "DNS: über B (🇳🇱 Niederlande)", dns.StatusText);

        c.AssignProgram(chrome, "Chrome", a.Id);
        dns.Step();
        Check("Kein Springen, solange der Tunnel gesund ist", dns.TunnelId == b.Id);
        c.SetTunnelEnabled(b.Id, false);
        dns.Step();
        Check("Ausgeschaltet → anderer Tunnel", dns.TunnelId == a.Id && sys.Flushes == 2, $"{dns.TunnelId} {sys.Flushes}");
        c.SetTunnelEnabled(b.Id, true);
        b.ForceStateForTest(TunnelState.Connected);

        // Endpoint-Hosts direkt
        lookup.Ports[(IpProto.Udp, 52000)] = 900;
        var qHost = IpPacket.BuildUdpV4(Ip("192.168.1.50"), Ip("192.168.1.1"), 52000, 53, DnsQ("nl.example.net"));
        Check("Servername eines Tunnels wird direkt aufgelöst", c.Engine.HandleOutbound(qHost, 7, 0) == OutboundVerdict.Pass);
        sys.Suffixes.Add("firma.example");
        int calls = sys.SuffixCalls;
        dns.Step();
        Check("Adapter-Suffixe höchstens einmal pro Minute", sys.SuffixCalls == calls);
        now += TimeSpan.FromSeconds(61);
        dns.Step();
        var qSuffix = IpPacket.BuildUdpV4(Ip("192.168.1.50"), Ip("192.168.1.1"), 52000, 53, DnsQ("pc.firma.example"));
        Check("Neue Adapter-Suffixe nach einer Minute", sys.SuffixCalls == calls + 1 && c.Engine.HandleOutbound(qSuffix, 7, 0) == OutboundVerdict.Pass);
        int flushes = sys.Flushes;
        sys.Servers.Add(System.Net.IPAddress.Parse("10.99.0.53"));
        sys.NetworkVersion++;
        dns.Step();
        Check("Netzwerkwechsel: sofort neu einlesen und Zwischenspeicher leeren", sys.SuffixCalls == calls + 2 && sys.Flushes == flushes + 1);
        var qCorp = IpPacket.BuildUdpV4(Ip("192.168.1.50"), Ip("10.99.0.53"), 52000, 53, DnsQ("intranet.corp.example.com"));
        Check("DNS-Server eines anderen Adapters (Firmen-VPN) bleibt direkt", c.Engine.HandleOutbound(qCorp, 7, 0) == OutboundVerdict.Pass);
        var qCorpTcp = TcpV4(Ip("192.168.1.50"), Ip("10.99.0.53"), 52001, 53, RatioVPN.Core.Net.TcpFlags.Syn);
        lookup.Ports[(IpProto.Tcp, 52001)] = 900;
        Check("… auch über TCP", c.Engine.HandleOutbound(qCorpTcp, 7, 0) == OutboundVerdict.Pass);

        // Gesundheit
        for (ushort p = 52010; p < 52013; p++)
        {
            lookup.Ports[(IpProto.Udp, p)] = 900;
            c.Engine.HandleOutbound(IpPacket.BuildUdpV4(Ip("192.168.1.50"), Ip("192.168.1.1"), p, 53, DnsQ("netflix.com")), 7, 0);
        }
        ticks += 3100;
        dns.Step();
        Check("DNS-Server antwortet nicht → anderer Tunnel", dns.TunnelId == b.Id, dns.TunnelId);
        c.SetTunnelEnabled(b.Id, false);
        dns.Step();
        Check("Ohne Ausweichen: direkt mit Hinweis", dns.TunnelId == null && dns.StatusText == "DNS: direkt – DNS-Server von A antwortet nicht", dns.StatusText);
        now += TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(1);
        dns.Step();
        Check("Nach 2 Minuten wieder wählbar", dns.TunnelId == a.Id, dns.TunnelId);
        c.SetTunnelEnabled(b.Id, true);
        b.ForceStateForTest(TunnelState.Connected);

        c.Settings.DnsMode = "off";
        dns.Step();
        Check("Aus → direkt", dns.TunnelId == null && c.Engine.DnsRouteTunnel == null && dns.StatusText == "DNS: direkt – ausgeschaltet", dns.StatusText);
        Check("Aus → auch Programme mit Regel fragen direkt", c.Engine.DnsServers.Count == 0);
        c.AssignProgram(chrome, "Chrome", null);
        Check("Ohne Regeln und ohne DNS-Tunnel ist die Umleitung aus", !cap.IsRunning);
        c.Settings.DnsMode = "auto";
        dns.Step();
        Check("Umleitung läuft wegen DNS auch ohne Regel", cap.IsRunning && dns.TunnelId != null);
        Check("Nur für DNS: schmaler Filter (nur Port 53)", cap.DnsOnly);
        int stops = cap.Stops;
        c.AssignProgram(chrome, "Chrome", a.Id);
        Check("Regel kommt dazu → voller Filter ohne Lücke (kein Stopp)", cap.IsRunning && !cap.DnsOnly && cap.Stops == stops && cap.ScopeSwitches == 1);
        c.AssignProgram(chrome, "Chrome", null);
        Check("Regel weg → wieder nur DNS", cap.IsRunning && cap.DnsOnly);
        c.Settings.DnsMode = b.Id;
        b.ForceStateForTest(TunnelState.Error);
        dns.Step();
        Check("Fester Tunnel nicht verbunden → direkt mit Hinweis", dns.TunnelId == null && dns.StatusText == "DNS: direkt – B ist nicht verbunden", dns.StatusText);
        b.ForceStateForTest(TunnelState.Connected);
        dns.Step();
        Check("Fester Tunnel verbunden → genutzt", dns.TunnelId == b.Id);
        c.Settings.DnsMode = "auto";
        a.ForceStateForTest(TunnelState.Error); b.ForceStateForTest(TunnelState.Error);
        dns.Step();
        Check("Kein Tunnel verbunden", dns.TunnelId == null && dns.StatusText == "DNS: direkt – kein Tunnel verbunden", dns.StatusText);
        Check("Ohne Tunnel und Regeln ist die Umleitung aus", !cap.IsRunning);
        cap.FailNextStart = true;
        a.ForceStateForTest(TunnelState.Connected);
        dns.Step();
        Check("Umleitung startet nicht → Status sagt die Wahrheit", c.CaptureError != null && dns.StatusText == "DNS: direkt – Umleitung nicht verfügbar", dns.StatusText);
        c.RetryCapture();
        dns.Step();
        Check("Umleitung läuft wieder → Status nennt den Tunnel", c.CaptureError == null && dns.StatusText.StartsWith("DNS: über A"), dns.StatusText);
        a.ForceStateForTest(TunnelState.Error);
        sys.Pid = null;
        dns.Step();
        Check("Unbekannte Dnscache-PID → 0", c.Engine.DnsServicePid == 0);
        Check("Zähler kommt vom Engine", dns.Forwarded == c.Engine.DnsForwarded && dns.Forwarded > 0);

        foreach (var t in new[] { a, b, host }) t.Stop();
        c.Dispose();
        try { Directory.Delete(dir, true); } catch { }
    }
}

static partial class DnsTests
{
    public static void Settings(CheckFn Check)
    {
        Console.WriteLine("DNS-Einstellung speichern:");
        var dir = Path.Combine(Path.GetTempPath(), "ratiovpn-test-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "settings.json");
        var c = new VpnController(new SettingsStore(path), new PlainProtector(), new FakeLookup(), null);
        c.Start();
        Check("Standard ist Automatisch", c.Settings.DnsMode == "auto");
        c.SetDnsMode("off");
        var c2 = new VpnController(new SettingsStore(path), new PlainProtector(), new FakeLookup(), null);
        c2.Start();
        Check("„Aus“ übersteht einen Neustart", c2.Settings.DnsMode == "off", c2.Settings.DnsMode);
        c2.Dispose();

        // Version 1.0 hat zwischendurch gespeichert: kennt weder DnsMode noch AutoRules
        var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        node.Remove("DnsMode");
        node["AutoRules"] = null;
        File.WriteAllText(path, node.ToJsonString());
        var c3 = new VpnController(new SettingsStore(path), new PlainProtector(), new FakeLookup(), null);
        c3.Start();
        Check("Nach einem Start von 1.0 aus settings.v2.json wiederhergestellt", c3.Settings.DnsMode == "off", c3.Settings.DnsMode);
        c3.Dispose();

        var b = c.ImportConfig("B.conf", DnsConf());
        c.SetDnsMode(b.Id);
        Check("Fester Tunnel wird gespeichert", c.Settings.DnsMode == b.Id);
        c.RemoveTunnel(b.Id);
        var c4 = new VpnController(new SettingsStore(path), new PlainProtector(), new FakeLookup(), null);
        c4.Start();
        Check("Fester Tunnel gelöscht → Automatisch (gespeichert)", c.Settings.DnsMode == "auto" && c4.Settings.DnsMode == "auto", c4.Settings.DnsMode);
        c4.Dispose();
        c.SetDnsMode("gibtsnicht");
        Check("Unbekannter Wert → Automatisch", c.Settings.DnsMode == "auto");
        c.Dispose();
        try { Directory.Delete(dir, true); } catch { }
    }
}
