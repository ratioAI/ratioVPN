using System.Buffers.Binary;
using System.Collections.Concurrent;
using RatioVPN.Core.Net;
using RatioVPN.Core.WireGuard;

namespace RatioVPN.Core.Routing;

/// <summary>Findet heraus, welchem Prozess ein lokaler Port gehört.</summary>
public interface IProcessLookup
{
    /// <summary>PID des Besitzers von (Protokoll, lokaler Port) oder null. v6 = Adressfamilie des Pakets.</summary>
    int? GetPid(byte protocol, ushort localPort, bool v6, bool requireFresh);
    /// <summary>Vollständiger Pfad der .exe zu einer PID oder null.</summary>
    string? GetExePath(int pid);
    /// <summary>Startzeitpunkt des Prozesses (unterscheidet eine wiederverwendete PID) oder null, wenn unbekannt.</summary>
    long? GetStartTime(int pid) => null;
}

/// <summary>Gibt Pakete an den Netzwerkstack des Betriebssystems zurück (als eingehend).</summary>
public interface IPacketInjector
{
    void InjectInbound(byte[] packet, int length, uint ifIdx, uint subIfIdx);
}

public enum OutboundVerdict
{
    /// <summary>Normal ins Internet weiterleiten.</summary>
    Pass,
    /// <summary>Verwerfen (Kill-Switch, IPv6 eines VPN-Programms usw.).</summary>
    Drop,
    /// <summary>Wurde in einen Tunnel geschickt.</summary>
    Tunneled,
}

/// <summary>
/// Herzstück des Split-Tunnelings: entscheidet pro ausgehendem Paket anhand des
/// besitzenden Programms, ob es direkt oder durch welchen WireGuard-Tunnel geht,
/// und übersetzt Adressen hin und zurück (NAT).
/// </summary>
public sealed class RoutingEngine : IDisposable
{
    private sealed class PortEntry
    {
        public int Pid;
        public string? TunnelId;
        public int RuleVersion;
        public long LastSeen;
        public long ResolvedAt;
        /// <summary>Zähler des Prozesses (nur wenn er getunnelt wird).</summary>
        public PidTraffic? Traffic;
    }

    private sealed class NatEntry
    {
        public uint LanAddr;
        public uint IfIdx;
        public uint SubIfIdx;
        public long LastSeen;
        public byte Protocol;
        public PidTraffic? Traffic;
        /// <summary>DNS über TCP: ursprüngliches Ziel (z. B. Router), wird auf dem Rückweg als Absender eingesetzt. 0 = normal.</summary>
        public uint OrigDstV4;
    }

    /// <summary>Gewählter DNS-Tunnel samt DNS-Server (unveränderlich, damit beides zusammen gelesen wird).</summary>
    private sealed record DnsRouteInfo(string TunnelId, uint Server);

    /// <summary>NAT-Schlüssel ohne String-Hashing (Tunnel wird per Referenz verglichen).</summary>
    private readonly record struct NatKey(WgTunnel Tunnel, byte Protocol, ushort Port);

    /// <summary>Eine DNS-Nachricht beginnt mit ihrer 16-Bit-ID.</summary>
    private const int DnsIdLength = 2;

    private readonly IProcessLookup _lookup;
    private readonly IPacketInjector _injector;
    private readonly ConcurrentDictionary<string, WgTunnel> _tunnels = new();
    private readonly ConcurrentDictionary<string, bool> _disabled = new();
    private readonly ConcurrentDictionary<(byte, ushort, int), PortEntry> _ports = new();
    private readonly ConcurrentDictionary<(byte Protocol, ushort Port), string> _localPortRules = new();
    private readonly ConcurrentDictionary<NatKey, NatEntry> _nat = new();
    private readonly ConcurrentDictionary<int, PidTraffic> _traffic = new();
    private readonly ConcurrentDictionary<int, (string? Path, long? Started, long Time)> _exeCache = new();
    private volatile IReadOnlyDictionary<string, string> _rules = new Dictionary<string, string>();
    private volatile IReadOnlyDictionary<int, string> _pidRules = new Dictionary<int, string>();
    private int _ruleVersion;
    private readonly Timer _cleanup;
    private readonly DnsForwarder _dns = new();
    private volatile DnsRouteInfo? _dnsRoute;
    private volatile IReadOnlyCollection<string> _dnsDirect = Array.Empty<string>();
    private volatile HashSet<System.Net.IPAddress> _dnsDirectServers = new();
    private volatile IReadOnlyDictionary<string, uint> _dnsServers = new Dictionary<string, uint>();

    /// <summary>Zeitquelle für die DNS-Weiterleitung (Tests drehen sie weiter).</summary>
    internal Func<long> Ticks = () => Environment.TickCount64;

    /// <summary>Nur für Tests: bekommt jedes Paket, das in einen Tunnel ginge, statt es zu senden.</summary>
    internal Action<WgTunnel, byte[]>? TunnelSendHook;

    /// <summary>PID des Windows-Dienstes Dnscache (0 = unbekannt: seine Anfragen gelten dann wie die eines Programms ohne Regel).</summary>
    public int DnsServicePid { get; set; }

    /// <summary>Tunnel, durch den die Namensanfragen von Windows gehen (null = direkt).</summary>
    public string? DnsRouteTunnel => _dnsRoute?.TunnelId;

    /// <summary>Weitergeleitete DNS-Anfragen seit Start.</summary>
    public long DnsForwarded => _dns.Forwarded;

    public int OwnPid { get; } = Environment.ProcessId;

    /// <summary>Programme ohne aktive Verbindung blockieren statt direkt zu verbinden.</summary>
    public bool KillSwitch { get; set; } = true;

    public long DroppedPackets => Interlocked.Read(ref _dropped);
    private long _dropped;

    public RoutingEngine(IProcessLookup lookup, IPacketInjector injector)
    {
        _lookup = lookup;
        _injector = injector;
        _cleanup = new Timer(_ => Cleanup(), null, 30_000, 30_000);
    }

    // ---------------- Konfiguration ----------------

    /// <summary>Regeln: .exe-Pfad (beliebige Schreibweise) → Tunnel-ID.</summary>
    public void SetRules(IEnumerable<KeyValuePair<string, string>> rules)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in rules) d[NormalizePath(kv.Key)] = kv.Value;
        _rules = d;
        Interlocked.Increment(ref _ruleVersion);
    }

    /// <summary>
    /// Regeln für einzelne Prozesse (z. B. zwei Fenster desselben Programms). Sie haben Vorrang
    /// vor der Programm-Regel. Wert = Tunnel-ID oder <see cref="DirectRule"/> für "ohne VPN".
    /// </summary>
    public void SetPidRules(IEnumerable<KeyValuePair<int, string>> rules)
    {
        _pidRules = rules.ToDictionary(kv => kv.Key, kv => kv.Value);
        Interlocked.Increment(ref _ruleVersion);
    }

    /// <summary>Markiert in Prozess-Regeln "direkt ohne VPN" (überschreibt eine Programm-Regel).</summary>
    public const string DirectRule = "";

    /// <summary>Markiert in Prozess-Regeln "blockiert": kein Internet, nur LAN (nie die echte IP).</summary>
    public const string BlockRule = "!";

    /// <summary>DNS-Anfragen von Windows durch diesen Tunnel an diesen DNS-Server leiten (null = direkt).</summary>
    public void SetDnsRoute(string? tunnelId, uint dnsServerV4) =>
        _dnsRoute = tunnelId == null ? null : new DnsRouteInfo(tunnelId, dnsServerV4);

    /// <summary>
    /// DNS-Server je Tunnel: Programme mit VPN-Regel, die selbst Namen auflösen (z. B. Chrome, Edge), fragen über
    /// ihren eigenen Tunnel diesen Server. Fehlt ihr Tunnel hier, gehen ihre Anfragen durch den DNS-Tunnel.
    /// </summary>
    public void SetDnsServers(IReadOnlyDictionary<string, uint> servers) => _dnsServers = new Dictionary<string, uint>(servers);

    internal IReadOnlyDictionary<string, uint> DnsServers => _dnsServers;

    /// <summary>Namen bzw. Endungen, die immer direkt aufgelöst werden (Adapter-Suffixe, Servernamen der Tunnel).</summary>
    public void SetDnsDirectNames(IReadOnlyCollection<string> suffixes) => _dnsDirect = suffixes.ToArray();

    /// <summary>DNS-Server, deren Anfragen direkt bleiben (z. B. eines Firmen-VPN-Adapters).</summary>
    public void SetDnsDirectServers(IReadOnlyCollection<System.Net.IPAddress> servers) => _dnsDirectServers = new HashSet<System.Net.IPAddress>(servers);

    /// <summary>Unbeantwortete DNS-Anfragen in Folge über diesen Tunnel.</summary>
    public int DnsUnansweredStreak(string tunnelId) => _dns.Streak(tunnelId, Ticks());

    public void ResetDnsHealth(string tunnelId) => _dns.Reset(tunnelId);

    public void AddTunnel(WgTunnel t)
    {
        _tunnels[t.Id] = t;
        t.PacketReceived += OnTunnelPacket;
    }

    public void RemoveTunnel(string id)
    {
        if (_tunnels.TryRemove(id, out var t))
        {
            t.PacketReceived -= OnTunnelPacket;
            t.Stop();
        }
        _disabled.TryRemove(id, out _);
        _dns.RemoveTunnel(id);
        foreach (var k in _nat.Keys.Where(k => k.Tunnel.Id == id).ToList()) _nat.TryRemove(k, out _);
    }

    /// <summary>Vom Nutzer getrennt: Programme dieses Tunnels werden (bei Kill-Switch) blockiert.</summary>
    public void SetTunnelEnabled(string id, bool enabled)
    {
        if (enabled) _disabled.TryRemove(id, out _);
        else _disabled[id] = true;
    }

    public bool IsTunnelEnabled(string id) => !_disabled.ContainsKey(id);

    /// <summary>
    /// Alle Pakete dieses lokalen Ports gehen durch den Tunnel (Proxy für Ratio Console). Die Regel hat Vorrang vor allen
    /// anderen, gilt auch für Ratio VPN selbst und verwirft die Pakete, solange der Tunnel nicht läuft.
    /// </summary>
    public void SetLocalPortRule(byte protocol, ushort localPort, string tunnelId) => _localPortRules[(protocol, localPort)] = tunnelId;

    /// <summary>
    /// Entfernt die Regel samt den NAT-Einträgen des Ports in allen Tunneln. Späte Pakete aus dem Tunnel kämen sonst an
    /// einem geschlossenen Port an, und Windows antwortete mit RST oder ICMP direkt mit der echten IP.
    /// </summary>
    public void RemoveLocalPortRule(byte protocol, ushort localPort)
    {
        _localPortRules.TryRemove((protocol, localPort), out _);
        foreach (var tunnel in _tunnels.Values) _nat.TryRemove(new NatKey(tunnel, protocol, localPort), out _);
    }

    public int LocalPortRuleCount => _localPortRules.Count;

    public static string NormalizePath(string p) => p.Replace('/', '\\').Trim().ToLowerInvariant();

    // ---------------- Ausgehend ----------------

    public OutboundVerdict HandleOutbound(Span<byte> packet, uint ifIdx, uint subIfIdx)
    {
        bool rewritten = false;
        try
        {
            return Decide(packet, ifIdx, subIfIdx, ref rewritten);
        }
        catch
        {
            // Interner Fehler: nie ein schon umgeschriebenes Paket ins Internet lassen, und mit Kill-Switch auch kein
            // Paket, dessen Programm unbekannt ist (es könnte ein VPN-Programm sein → echte IP).
            if (rewritten || KillSwitch) { Interlocked.Increment(ref _dropped); return OutboundVerdict.Drop; }
            return OutboundVerdict.Pass;
        }
    }

    private OutboundVerdict Decide(Span<byte> packet, uint ifIdx, uint subIfIdx, ref bool rewritten)
    {
        if (!IpPacket.TryParse(packet, out var info) || !info.HasPorts) return OutboundVerdict.Pass;

        if (_localPortRules.TryGetValue((info.Protocol, info.SrcPort), out var portTunnel))
        {
            // Auch bei einem internen Fehler darf ein Paket dieses Ports nie direkt hinaus.
            rewritten = true;
            return RouteLocalPort(packet, info, portTunnel, ifIdx, subIfIdx, ref rewritten);
        }

        if (info.DstPort == 53 && (_dnsRoute != null || _dnsServers.Count > 0))
        {
            var dnsVerdict = TryRouteDns(packet, info, ifIdx, subIfIdx, ref rewritten);
            if (dnsVerdict != null) return dnsVerdict.Value;
        }

        var port = ResolvePort(info);
        var tunnelId = port?.TunnelId;
        if (tunnelId == null) return OutboundVerdict.Pass;

        // Blockiert (z. B. von der Automatik, wenn keine Verbindung frei ist): nur LAN erlaubt.
        if (tunnelId == BlockRule)
        {
            if (info.Version == 4 && CidrSet.IsLocalV4(info.DstV4)) return OutboundVerdict.Pass;
            Interlocked.Increment(ref _dropped);
            return OutboundVerdict.Drop;
        }

        // IPv6 eines VPN-Programms blockieren, damit es auf IPv4 (durch den Tunnel) ausweicht.
        if (info.Version == 6) { Interlocked.Increment(ref _dropped); return OutboundVerdict.Drop; }
        if (info.IsFragment) { Interlocked.Increment(ref _dropped); return OutboundVerdict.Drop; }

        if (!_tunnels.TryGetValue(tunnelId, out var tunnel))
        {
            // Regel auf eine Verbindung, die es nicht (mehr) gibt, z. B. nicht ladbar: wie getrennt behandeln.
            if (KillSwitch && !(info.Version == 4 && CidrSet.IsLocalV4(info.DstV4))) { Interlocked.Increment(ref _dropped); return OutboundVerdict.Drop; }
            return OutboundVerdict.Pass;
        }

        // LAN-Ziele (Drucker, Router, Chromecast …) und Ziele außerhalb von AllowedIPs bleiben direkt.
        if (CidrSet.IsLocalV4(info.DstV4) || !tunnel.Config.AllowedIps.ContainsV4(info.DstV4))
            return OutboundVerdict.Pass;

        if (!IsTunnelEnabled(tunnelId))
        {
            if (KillSwitch) { Interlocked.Increment(ref _dropped); return OutboundVerdict.Drop; }
            return OutboundVerdict.Pass;
        }

        if (!tunnel.IsRunning)
        {
            // Statisches Lambda mit Zustand: ein gefangenes "tunnel" würde bei JEDEM Aufruf eine Closure anlegen.
            ThreadPool.QueueUserWorkItem(static t => { try { t.Start(); } catch { } }, tunnel, preferLocal: false);
        }

        var traffic = port!.Traffic ??= _traffic.GetOrAdd(port.Pid, _ => new PidTraffic());
        return SendThroughTunnel(packet, info, tunnel, ifIdx, subIfIdx, traffic, 0, ref rewritten);
    }

    /// <summary>
    /// Paket eines Ports mit Port-Regel: durch den Tunnel oder verwerfen, unabhängig vom Kill-Switch. Es gibt keine
    /// Ausnahme fürs Heimnetz, denn der DNS-Server des Tunnels liegt oft in einem privaten Bereich (z. B. 10.2.0.1).
    /// </summary>
    private OutboundVerdict RouteLocalPort(Span<byte> packet, in PacketInfo info, string tunnelId, uint ifIdx, uint subIfIdx, ref bool rewritten)
    {
        if (info.Version != 4 || info.IsFragment || !_tunnels.TryGetValue(tunnelId, out var tunnel) || !tunnel.IsRunning
            || !IsTunnelEnabled(tunnelId) || !tunnel.Config.AllowedIps.ContainsV4(info.DstV4))
        {
            Interlocked.Increment(ref _dropped);
            return OutboundVerdict.Drop;
        }
        return SendThroughTunnel(packet, info, tunnel, ifIdx, subIfIdx, null, 0, ref rewritten);
    }

    /// <summary>NAT-Eintrag anlegen, Absender auf die Tunneladresse setzen und das Paket (ggf. segmentiert) senden.</summary>
    private OutboundVerdict SendThroughTunnel(Span<byte> packet, in PacketInfo info, WgTunnel tunnel, uint ifIdx, uint subIfIdx,
        PidTraffic? traffic, uint origDstV4, ref bool rewritten)
    {
        var cfg = tunnel.Config;
        var now = Environment.TickCount64;
        var nat = _nat.GetOrAdd(new NatKey(tunnel, info.Protocol, info.SrcPort), _ => new NatEntry());
        nat.LanAddr = info.SrcV4;
        nat.IfIdx = ifIdx;
        nat.SubIfIdx = subIfIdx;
        nat.LastSeen = now;
        nat.Protocol = info.Protocol;
        nat.OrigDstV4 = origDstV4;
        nat.Traffic = traffic;
        traffic?.AddOut(info.TotalLength, now);

        rewritten = true;
        IpPacket.SetSrcV4(packet, tunnel.AddressV4Raw);

        bool isSyn = info.Protocol == IpProto.Tcp && (info.TcpFlags & TcpFlags.Syn) != 0;
        if (isSyn) IpPacket.ClampMss(packet, cfg.Mtu - 40);

        var pkt = packet[..info.TotalLength];
        if (info.TotalLength > cfg.Mtu)
        {
            if (info.Protocol == IpProto.Tcp)
            {
                foreach (var seg in IpPacket.SegmentTcpV4(pkt, cfg.Mtu)) SendToTunnel(tunnel, seg);
                return OutboundVerdict.Tunneled;
            }
            Interlocked.Increment(ref _dropped);
            return OutboundVerdict.Drop; // zu großes UDP-Paket – die Anwendung verkleinert selbst
        }

        IpPacket.FixChecksumsV4(pkt);
        SendToTunnel(tunnel, pkt);
        return OutboundVerdict.Tunneled;
    }

    private static System.Net.IPAddress DstAddress(ReadOnlySpan<byte> packet, in PacketInfo info) =>
        info.Version == 4 ? new System.Net.IPAddress(packet.Slice(16, 4)) : new System.Net.IPAddress(packet.Slice(24, 16));

    private void SendToTunnel(WgTunnel tunnel, ReadOnlySpan<byte> pkt)
    {
        var hook = TunnelSendHook;
        if (hook != null) { hook(tunnel, pkt.ToArray()); return; }
        tunnel.SendPacket(pkt);
    }

    /// <summary>
    /// DNS-Anfragen (Port 53) umleiten: Programme mit VPN-Regel fragen über ihren Tunnel dessen DNS-Server, alle
    /// anderen (auch der Windows-Dienst Dnscache) über den DNS-Tunnel. null = nicht umleiten (normale Regeln gelten),
    /// sonst die Entscheidung.
    /// </summary>
    private OutboundVerdict? TryRouteDns(Span<byte> packet, in PacketInfo info, uint ifIdx, uint subIfIdx, ref bool rewritten)
    {
        int pid = _lookup.GetPid(info.Protocol, info.SrcPort, info.Version == 6, requireFresh: true) ?? 0;
        if (pid == 0 || pid == OwnPid) return null;
        var appTunnel = pid == DnsServicePid ? null : TunnelForPid(pid, _rules);
        if (appTunnel == BlockRule) return null;

        WgTunnel? tunnel = null;
        uint server = 0;
        if (appTunnel != null && _dnsServers.TryGetValue(appTunnel, out var own) && Usable(appTunnel, out var t))
            (tunnel, server) = (t, own);
        else if (_dnsRoute is { } route && Usable(route.TunnelId, out var rt))
            (tunnel, server) = (rt, route.Server);
        if (tunnel == null) return null;

        var direct = _dnsDirectServers;
        if (direct.Count > 0 && direct.Contains(DstAddress(packet, info))) return OutboundVerdict.Pass;

        if (info.Protocol == IpProto.Tcp)
        {
            if (info.Version == 6 || info.IsFragment) { Interlocked.Increment(ref _dropped); return OutboundVerdict.Drop; }
            bool syn = (info.TcpFlags & TcpFlags.Syn) != 0 && (info.TcpFlags & TcpFlags.Ack) == 0;
            uint origDst = info.DstV4;
            rewritten = true;
            IpPacket.SetDstV4(packet, server);
            var verdict = SendThroughTunnel(packet, info, tunnel, ifIdx, subIfIdx, null, origDst, ref rewritten);
            if (syn && verdict == OutboundVerdict.Tunneled) _dns.CountForwarded();
            return verdict;
        }

        if (info.IsFragment) return OutboundVerdict.Pass;
        int udpStart = info.IpHeaderLength + 8;
        if (info.TotalLength < udpStart) return OutboundVerdict.Pass;
        var payload = packet[udpStart..info.TotalLength];
        if (!DnsQuery.TryReadName(payload, out var name) || DnsQuery.IsLocal(name, _dnsDirect)) return OutboundVerdict.Pass;

        var entry = new DnsForwarder.Pending
        {
            Request = packet[..info.TotalLength].ToArray(),
            Server = server,
            IfIdx = ifIdx,
            SubIfIdx = subIfIdx,
            SentAt = Ticks(),
            QueryId = BinaryPrimitives.ReadUInt16BigEndian(payload),
        };
        if (!_dns.TryAdd(tunnel, p => _nat.ContainsKey(new NatKey(tunnel, IpProto.Udp, p)), entry, out var port))
            return OutboundVerdict.Pass;
        var fwd = IpPacket.BuildUdpV4(tunnel.AddressV4Raw, server, port, 53, payload);
        SendToTunnel(tunnel, fwd);
        _dns.CountForwarded();
        return OutboundVerdict.Tunneled;
    }

    private bool Usable(string tunnelId, out WgTunnel tunnel) =>
        _tunnels.TryGetValue(tunnelId, out tunnel!) && tunnel.IsRunning && IsTunnelEnabled(tunnelId);

    private PortEntry? ResolvePort(in PacketInfo info)
    {
        var rules = _rules;
        if (rules.Count == 0 && _pidRules.Count == 0) return null;

        var key = (info.Protocol, info.SrcPort, info.Version);
        long now = Environment.TickCount64;
        int ver = Volatile.Read(ref _ruleVersion);
        bool newTcp = info.Protocol == IpProto.Tcp && (info.TcpFlags & TcpFlags.Syn) != 0 && (info.TcpFlags & TcpFlags.Ack) == 0;

        if (_ports.TryGetValue(key, out var e))
        {
            bool stale = newTcp
                         || (info.Protocol == IpProto.Udp && now - e.LastSeen > 5_000)
                         || (e.Pid == 0 && now - e.ResolvedAt > 1_000);
            if (!stale)
            {
                e.LastSeen = now;
                if (e.RuleVersion != ver)
                {
                    e.TunnelId = TunnelForPid(e.Pid, rules);
                    e.RuleVersion = ver;
                }
                return e;
            }
        }

        int pid = _lookup.GetPid(info.Protocol, info.SrcPort, info.Version == 6, requireFresh: true) ?? 0;
        var entry = new PortEntry
        {
            Pid = pid,
            TunnelId = TunnelForPid(pid, rules),
            RuleVersion = ver,
            LastSeen = now,
            ResolvedAt = now,
        };
        _ports[key] = entry;
        return entry;
    }

    private string? TunnelForPid(int pid, IReadOnlyDictionary<string, string> rules)
    {
        if (pid <= 4 || pid == OwnPid) return null;
        if (_pidRules.TryGetValue(pid, out var pidRule)) return pidRule == DirectRule ? null : pidRule;
        var path = ExePath(pid);
        if (path == null) return null;
        return rules.TryGetValue(path, out var id) ? id : null;
    }

    private string? ExePath(int pid)
    {
        long now = Environment.TickCount64;
        // Windows vergibt freie PIDs schnell neu: ohne Abgleich der Startzeit erbte ein neues Programm den Pfad
        // (und damit die Regel) des beendeten und ginge womöglich mit der echten IP ins Netz.
        long? started = _lookup.GetStartTime(pid);
        if (_exeCache.TryGetValue(pid, out var c) && now - c.Time < 30_000 && c.Started == started) return c.Path;
        var p = _lookup.GetExePath(pid);
        var norm = p != null ? NormalizePath(p) : null;
        _exeCache[pid] = (norm, started, now);
        return norm;
    }

    // ---------------- Eingehend ----------------

    private void OnTunnelPacket(WgTunnel t, byte[] buf, int len)
    {
        var span = buf.AsSpan(0, len);
        if (!IpPacket.TryParse(span, out var info) || info.Version != 4 || !info.HasPorts) return;
        if (info.Protocol != IpProto.Tcp && info.Protocol != IpProto.Udp) return;
        if (info.DstV4 != t.AddressV4Raw) return;
        if (info.Protocol == IpProto.Udp && info.SrcPort == 53 && TryInjectDnsReply(t, span, info)) return;
        if (!_nat.TryGetValue(new NatKey(t, info.Protocol, info.DstPort), out var nat)) return;

        long now = Environment.TickCount64;
        nat.LastSeen = now;
        nat.Traffic?.AddIn(info.TotalLength, now);
        // In-place im Empfangspuffer des Tunnels: das Einspeisen kopiert synchron, danach wird der Puffer wiederverwendet.
        var pkt = span[..info.TotalLength];
        IpPacket.SetDstV4(pkt, nat.LanAddr);
        if (nat.OrigDstV4 != 0) IpPacket.SetSrcV4(pkt, nat.OrigDstV4);
        IpPacket.FixChecksumsV4(pkt);
        _injector.InjectInbound(buf, info.TotalLength, nat.IfIdx, nat.SubIfIdx);
    }

    /// <summary>
    /// Antwort auf eine weitergeleitete DNS-Anfrage an deren Absender zurückgeben. false, wenn keine offene Anfrage mit
    /// derselben ID passt: dann geht das Paket den normalen Weg über das NAT.
    /// </summary>
    private bool TryInjectDnsReply(WgTunnel t, ReadOnlySpan<byte> packet, in PacketInfo info)
    {
        int start = info.IpHeaderLength + 8;
        if (info.TotalLength < start + DnsIdLength) return false;
        var payload = packet[start..info.TotalLength];
        ushort id = BinaryPrimitives.ReadUInt16BigEndian(payload);
        if (!_dns.TryTakeReply(t, info.DstPort, info.SrcV4, id, Ticks(), out var pending)) return false;
        var reply = IpPacket.BuildUdpReply(pending.Request, payload);
        _injector.InjectInbound(reply, reply.Length, pending.IfIdx, pending.SubIfIdx);
        return true;
    }

    // ---------------- Aufräumen ----------------

    private void Cleanup()
    {
        _dns.Sweep(Ticks());
        long now = Environment.TickCount64;
        foreach (var kv in _nat)
        {
            long idle = now - kv.Value.LastSeen;
            long limit = kv.Value.Protocol == IpProto.Tcp ? 15 * 60_000 : 3 * 60_000;
            if (idle > limit) _nat.TryRemove(kv.Key, out _);
        }
        foreach (var kv in _ports)
            if (now - kv.Value.LastSeen > 15 * 60_000) _ports.TryRemove(kv.Key, out _);
        foreach (var kv in _exeCache)
            if (now - kv.Value.Time > 60_000) _exeCache.TryRemove(kv.Key, out _);
        foreach (var kv in _traffic)
            if (now - Volatile.Read(ref kv.Value.LastTick) > 15 * 60_000) _traffic.TryRemove(kv.Key, out _);
    }

    /// <summary>Getunnelter Verkehr eines Prozesses seit Programmstart (false, wenn er nie getunnelt wurde).</summary>
    public bool TryGetTraffic(int pid, out PidTrafficSnapshot snapshot)
    {
        if (_traffic.TryGetValue(pid, out var t)) { snapshot = t.Snapshot(); return true; }
        snapshot = default;
        return false;
    }

    /// <summary>Anzahl aktiver Verbindungen pro Tunnel (für die Anzeige).</summary>
    public int ActiveFlows(string tunnelId)
    {
        long now = Environment.TickCount64;
        int n = 0;
        foreach (var kv in _nat)
            if (kv.Key.Tunnel.Id == tunnelId && now - kv.Value.LastSeen < 60_000) n++;
        return n;
    }

    public void Dispose() => _cleanup.Dispose();
}
