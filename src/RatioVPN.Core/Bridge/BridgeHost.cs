using RatioVPN.Core.WireGuard;

namespace RatioVPN.Core.Bridge;

/// <summary>
/// Ratio VPN aus Sicht von Ratio Console: Verbindungen mit Land und öffentlicher IP, der aktuelle Server je Land (bleibt,
/// bis er ausfällt, dann der nächste bereite), Verbinden, Kill-Switch und Port-Regeln. Der Stand wird im Takt-Thread
/// berechnet und als unveränderliches Abbild für die Threads von Pipe und Proxy bereitgehalten.
/// </summary>
public sealed class BridgeHost : IBridgeHost, IDisposable
{
    private sealed record View(IReadOnlyList<BridgeConnectionInfo> Connections, IReadOnlyDictionary<string, string> Current, bool KillSwitch)
    {
        public static readonly View Empty = new(Array.Empty<BridgeConnectionInfo>(), new Dictionary<string, string>(), false);

        public bool SameAs(View other) =>
            KillSwitch == other.KillSwitch
            && Connections.SequenceEqual(other.Connections)
            && Current.Count == other.Current.Count
            && Current.All(kv => other.Current.TryGetValue(kv.Key, out var id) && id == kv.Value);
    }

    private readonly IBridgeController _controller;
    private readonly IControllerLoop _loop;
    private readonly Action<string>? _log;
    private volatile View _view = View.Empty;
    /// <summary>Nur im Takt-Thread.</summary>
    private bool _wasEnabled;

    public BridgeHost(IBridgeController controller, IControllerLoop loop, Action<string>? log = null)
    {
        _controller = controller;
        _loop = loop;
        _log = log;
        controller.Changed += OnControllerChanged;
        loop.Stepped += Refresh;
        loop.Post(Refresh);
    }

    public bool IsEnabled => _controller.BridgeEnabled;

    public IReadOnlyList<BridgeConnectionInfo> Connections => _view.Connections;

    public bool KillSwitch => _controller.KillSwitch;

    public event Action? Changed;

    public string? CurrentTunnelFor(string country) => _view.Current.GetValueOrDefault(country);

    public Task<bool> ConnectCountryAsync(string country) => _loop.InvokeAsync(() => ConnectCountry(country));

    public Task SetKillSwitchAsync(bool on) => _loop.InvokeAsync(() => _controller.KillSwitch = on);

    public bool AddPortRule(byte protocol, ushort port, string tunnelId) => _controller.AddPortRule(protocol, port, tunnelId);

    public void RemovePortRule(byte protocol, ushort port) => _controller.RemovePortRule(protocol, port);

    public void Dispose()
    {
        _controller.Changed -= OnControllerChanged;
        _loop.Stepped -= Refresh;
    }

    private void OnControllerChanged() => _loop.Post(Refresh);

    /// <summary>Im Takt-Thread: Abbild neu berechnen und eine Änderung melden. Ohne Freigabe bleibt es leer.</summary>
    private void Refresh()
    {
        try
        {
            bool enabled = _controller.BridgeEnabled;
            var view = enabled ? Read(_view) : View.Empty;
            bool changed = enabled != _wasEnabled || !view.SameAs(_view);
            _wasEnabled = enabled;
            _view = view;
            if (changed) Changed?.Invoke();
        }
        catch (Exception ex)
        {
            // Läuft im Takt von Ratio VPN: ein Fehler hier darf Automatik und Oberfläche nicht stören.
            _log?.Invoke($"Ratio Console: Stand nicht lesbar: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private View Read(View previous)
    {
        var tunnels = _controller.ReadTunnels();
        var current = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var country in tunnels.Select(t => t.Country).Where(c => c.Length > 0).Distinct())
        {
            if (BridgeTunnelChoice.Current(tunnels, country, previous.Current.GetValueOrDefault(country)) is { } id)
                current[country] = id;
        }
        var connections = tunnels.Select(t => new BridgeConnectionInfo(t.Id, t.Name, t.Country, BridgeTunnelChoice.StateOf(t), t.PublicIp, t.DnsServer))
            .ToList();
        return new View(connections, current, _controller.KillSwitch);
    }

    /// <summary>Im Takt-Thread. false, wenn das Land keinen Server hat.</summary>
    private bool ConnectCountry(string country)
    {
        var tunnels = _controller.ReadTunnels();
        if (BridgeTunnelChoice.Current(tunnels, country, previous: null) != null) return true;
        var pick = BridgeTunnelChoice.ToConnect(tunnels, country);
        if (pick == null) return false;
        if (!BridgeTunnelChoice.IsStarting(pick)) _controller.Connect(pick.Id);
        return true;
    }
}

/// <summary>Wahl der Server je Land, ohne Zustand (lässt sich ohne laufende Tunnel prüfen).</summary>
internal static class BridgeTunnelChoice
{
    /// <summary>
    /// Server für neue Proxy-Verbindungen: der bisherige, solange er bereit ist; sonst ein bereiter mit bestätigtem Land,
    /// bevorzugt ohne Programmregel und mit wenig Ausfällen, dann nach Name. null, wenn keiner bereit ist.
    /// </summary>
    public static string? Current(IReadOnlyList<BridgeTunnel> tunnels, string country, string? previous)
    {
        var ready = tunnels.Where(t => t.Country == country && t.CountryConfirmed && t.Ready).ToList();
        if (previous != null && ready.Any(t => t.Id == previous)) return previous;
        return ready
            .OrderBy(t => t.InUse)
            .ThenBy(t => AutoPilot.ReliabilityTierOf(t.RecentFailures))
            .ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault()?.Id;
    }

    /// <summary>
    /// Server, den „connect“ nimmt: einer, der schon hochfährt, sonst bevorzugt einer ohne Programmregel, mit bestätigtem
    /// Land und wenig Ausfällen. null, wenn das Land keinen Server hat.
    /// </summary>
    public static BridgeTunnel? ToConnect(IReadOnlyList<BridgeTunnel> tunnels, string country) =>
        tunnels.Where(t => t.Country == country)
            .OrderBy(t => !IsStarting(t))
            .ThenBy(t => t.InUse)
            .ThenBy(t => !t.CountryConfirmed)
            .ThenBy(t => AutoPilot.ReliabilityTierOf(t.RecentFailures))
            .ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();

    /// <summary>Eingeschaltet, läuft und ist verbunden oder verbindet gerade.</summary>
    public static bool IsStarting(BridgeTunnel t) => t.Enabled && t.Running && t.State is TunnelState.Connecting or TunnelState.Connected;

    public static BridgeConnectionState StateOf(BridgeTunnel t)
    {
        if (!t.Enabled) return BridgeConnectionState.Off;
        if (t.Ready) return BridgeConnectionState.Connected;
        return t.Running && t.State == TunnelState.Connecting ? BridgeConnectionState.Connecting : BridgeConnectionState.Down;
    }
}
