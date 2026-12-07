using System.Net;
using System.Net.Sockets;
using RatioVPN.Core.Countries;
using RatioVPN.Core.L10n;
using RatioVPN.Core.Net;
using RatioVPN.Core.WireGuard;

namespace RatioVPN.Core.Dns;

/// <summary>
/// Wählt im Takt der Automatik den Tunnel, durch den die Namensanfragen von Windows gehen, führt die DNS-Gesundheit
/// pro Tunnel und liefert den Status-Text für die Oberfläche.
/// </summary>
public sealed class DnsRoute
{
    /// <summary>So viele unbeantwortete Anfragen hintereinander sperren einen Tunnel für DNS.</summary>
    public const int MaxUnanswered = 3;
    public static readonly TimeSpan BadFor = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan SuffixRefresh = TimeSpan.FromMinutes(1);
    private static readonly uint Fallback = IpPacket.ParseV4(IPAddress.Parse("1.1.1.1"));

    private readonly VpnController _c;
    private readonly AutoPilot _ap;
    private readonly IDnsSystem _sys;
    private readonly Func<DateTime> _clock;
    private readonly Dictionary<string, DateTime> _bad = new();
    private IReadOnlyCollection<string> _suffixes = Array.Empty<string>();
    private DateTime _suffixesAt = DateTime.MinValue;
    private bool _first = true;
    private int _networkVersion;

    public string? TunnelId { get; private set; }
    public string StatusText { get; private set; } = L.T("dns.noTunnel");
    public long Forwarded => _c.Engine.DnsForwarded;

    public DnsRoute(VpnController c, AutoPilot ap, IDnsSystem sys, Func<DateTime>? clock = null)
    {
        _c = c;
        _ap = ap;
        _sys = sys;
        _clock = clock ?? (() => DateTime.UtcNow);
    }

    /// <summary>DNS-Server eines Tunnels: erste IPv4-Adresse aus DNS =, sonst 1.1.1.1; null, wenn er nicht durch den Tunnel erreichbar ist.</summary>
    public static uint? ServerFor(WgConfig cfg)
    {
        uint server = Fallback;
        foreach (var d in cfg.Dns)
            if (IPAddress.TryParse(d, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork) { server = IpPacket.ParseV4(ip); break; }
        return cfg.AllowedIps.ContainsV4(server) ? server : null;
    }

    public void Step()
    {
        var now = _clock();
        var engine = _c.Engine;
        engine.DnsServicePid = _sys.DnscachePid() ?? 0;

        int version = _sys.NetworkVersion;
        bool networkChanged = version != _networkVersion;
        if (networkChanged || now - _suffixesAt >= SuffixRefresh)
        {
            _networkVersion = version;
            _suffixes = _sys.AdapterSuffixes();
            _suffixesAt = now;
            engine.SetDnsDirectServers(_sys.DirectDnsServers());
        }
        var tunnels = _c.Tunnels;
        var direct = new List<string>(_suffixes);
        foreach (var t in tunnels)
            if (t.Config.EndpointHost.Length > 0 && !IPAddress.TryParse(t.Config.EndpointHost, out _)) direct.Add(t.Config.EndpointHost);
        engine.SetDnsDirectNames(direct);

        foreach (var t in tunnels)
            if (engine.DnsUnansweredStreak(t.Id) >= MaxUnanswered)
            {
                _bad[t.Id] = now + BadFor;
                engine.ResetDnsHealth(t.Id);
            }
        foreach (var id in _bad.Where(kv => kv.Value <= now).Select(kv => kv.Key).ToList()) _bad.Remove(id);

        var mode = _c.Settings.DnsMode ?? "auto";
        bool off = mode == "off";
        bool auto = off || mode == "auto" || mode.Length == 0 || tunnels.All(t => t.Id != mode);
        var usable = tunnels.Where(t => (auto || t.Id == mode) && _ap.IsReady(t.Id) && ServerFor(t.Config) != null).ToList();
        var candidates = usable.Where(t => !_bad.ContainsKey(t.Id)).ToList();

        // Programme mit VPN-Regel, die selbst Namen auflösen (Chrome, Edge), fragen über ihren eigenen Tunnel.
        engine.SetDnsServers(off
            ? new Dictionary<string, uint>()
            : tunnels.Where(t => _ap.IsReady(t.Id) && !_bad.ContainsKey(t.Id) && ServerFor(t.Config) != null)
                     .ToDictionary(t => t.Id, t => ServerFor(t.Config)!.Value));

        WgTunnel? pick = null;
        if (!off)
        {
            pick = candidates.FirstOrDefault(t => t.Id == TunnelId)
                   ?? candidates.OrderBy(t => _c.IsTunnelInUse(t.Id) ? 0 : 1)
                                .ThenBy(t => _ap.FailuresLast24h(t.Id))
                                .ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                                .FirstOrDefault();
        }

        if (_first || pick?.Id != TunnelId)
        {
            _first = false;
            TunnelId = pick?.Id;
            _c.SetDnsRoute(pick?.Id, pick != null ? ServerFor(pick.Config)!.Value : 0);
            try { _sys.FlushCache(); } catch { }
        }
        else if (networkChanged && TunnelId != null)
        {
            // Neues Netz: alte, evtl. vom Netz davor stammende Antworten verwerfen.
            try { _sys.FlushCache(); } catch { }
        }

        StatusText = Status(off, auto, mode, pick, usable, tunnels);
    }

    private string Status(bool off, bool auto, string mode, WgTunnel? pick, List<WgTunnel> usable, IReadOnlyList<WgTunnel> tunnels)
    {
        if (off) return L.T("dns.off");
        if (pick != null && _c.CaptureError != null) return L.T("dns.noCapture");
        if (pick != null)
        {
            var land = _ap.Countries.IsConfirmed(pick.Id) ? _ap.Countries.EffectiveCountry(pick.Id) : "";
            return land.Length > 0 ? L.T("dns.viaCountry", pick.Name, CountryNames.Label(land)) : L.T("dns.via", pick.Name);
        }
        var silent = usable.FirstOrDefault(t => _bad.ContainsKey(t.Id));
        if (silent != null) return L.T("dns.silent", silent.Name);
        if (!auto)
        {
            var fixedTunnel = tunnels.FirstOrDefault(t => t.Id == mode);
            if (fixedTunnel != null) return L.T("dns.notConnected", fixedTunnel.Name);
        }
        return L.T("dns.noTunnel");
    }
}
