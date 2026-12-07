using System.Net;
using System.Net.Sockets;
using RatioVPN.Core.Countries;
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
    public string StatusText { get; private set; } = "DNS: direkt – kein Tunnel verbunden";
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

        if (TunnelId != null && engine.DnsUnansweredStreak(TunnelId) >= MaxUnanswered)
        {
            _bad[TunnelId] = now + BadFor;
            engine.ResetDnsHealth(TunnelId);
        }
        foreach (var id in _bad.Where(kv => kv.Value <= now).Select(kv => kv.Key).ToList()) _bad.Remove(id);

        var mode = _c.Settings.DnsMode ?? "auto";
        bool off = mode == "off";
        bool auto = off || mode == "auto" || mode.Length == 0 || tunnels.All(t => t.Id != mode);
        var usable = tunnels.Where(t => (auto || t.Id == mode) && _ap.IsReady(t.Id) && ServerFor(t.Config) != null).ToList();
        var candidates = usable.Where(t => !_bad.ContainsKey(t.Id)).ToList();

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
        if (off) return "DNS: direkt – ausgeschaltet";
        if (pick != null && _c.CaptureError != null) return "DNS: direkt – Umleitung nicht verfügbar";
        if (pick != null)
        {
            var land = _ap.Countries.IsConfirmed(pick.Id) ? _ap.Countries.EffectiveCountry(pick.Id) : "";
            return land.Length > 0 ? $"DNS: über {pick.Name} ({CountryNames.Label(land)})" : $"DNS: über {pick.Name}";
        }
        var silent = usable.FirstOrDefault(t => _bad.ContainsKey(t.Id));
        if (silent != null) return $"DNS: direkt – DNS-Server von {silent.Name} antwortet nicht";
        if (!auto)
        {
            var fixedTunnel = tunnels.FirstOrDefault(t => t.Id == mode);
            if (fixedTunnel != null) return $"DNS: direkt – {fixedTunnel.Name} ist nicht verbunden";
        }
        return "DNS: direkt – kein Tunnel verbunden";
    }
}
