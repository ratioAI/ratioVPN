using System.Net;
using RatioVPN.Core.Update;

namespace RatioVPN.Core.Bridge;

/// <summary>
/// Führt die Operationen von Ratio Console aus: Status, Verbinden, Proxys je Land (geteilt, mit Zähler je Sitzung),
/// Kill-Switch und Ereignisse. Der Transport (Named Pipe) liegt in der App und reicht nur Zeilen herein.
/// </summary>
public sealed class BridgeService : IAsyncDisposable
{
    private const string StateConnected = "connected";
    private const string StateDown = "down";

    private sealed class Proxy
    {
        public required string Country { get; init; }
        public required Socks5Server Server { get; init; }
        public int Leases { get; set; }
    }

    /// <summary>Zustand eines Landes für die Ereignisse: aktueller Server (null = keiner verbunden) und seine öffentliche IP.</summary>
    private readonly record struct CountryView(string? Tunnel, string? PublicIp);

    private readonly IBridgeHost _host;
    private readonly Action<string>? _log;
    private readonly TunnelDns _dns;
    private readonly string _appVersion = SemVer.Of(typeof(BridgeService).Assembly).ToString();

    private readonly object _lock = new();
    private readonly List<BridgeSession> _sessions = new();
    private readonly Dictionary<string, Proxy> _proxies = new(StringComparer.Ordinal);
    private bool _disposed;

    private readonly object _changeLock = new();
    private Dictionary<string, CountryView> _lastCountries;
    private bool _lastKillSwitch;
    private int _changeQueued;

    public BridgeService(IBridgeHost host, Action<string>? log = null)
    {
        _host = host;
        _log = log;
        _dns = new TunnelDns(host, FindDnsServer);
        _lastCountries = ReadCountries();
        _lastKillSwitch = host.KillSwitch;
        host.Changed += OnHostChanged;
    }

    /// <summary>Ports der laufenden Proxys.</summary>
    public IReadOnlyList<int> ProxyPorts
    {
        get { lock (_lock) return _proxies.Values.Select(p => p.Server.Port).ToList(); }
    }

    public BridgeSession OpenSession(Func<string, Task> sendLine)
    {
        var session = new BridgeSession(sendLine, _log);
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _sessions.Add(session);
        }
        return session;
    }

    /// <summary>Verarbeitet eine Zeile und schickt die Antwort; die Aufgabe endet, wenn sie geschrieben ist.</summary>
    public async Task HandleLineAsync(BridgeSession session, string line)
    {
        BridgeReply reply = BridgeProtocol.TryParse(line, out var request, out var error)
            ? await ExecuteAsync(session, request).ConfigureAwait(false)
            : error;
        await session.SendAsync(BridgeProtocol.Serialize(reply)).ConfigureAwait(false);
    }

    /// <summary>Für den Pipe-Server: eine Zeile war länger als erlaubt und wurde verworfen, die Verbindung bleibt offen.</summary>
    public Task RejectTooLongAsync(BridgeSession session) =>
        session.SendAsync(BridgeProtocol.Serialize(new ErrorReply(BridgeErrors.TooLong)));

    /// <summary>Sitzung beenden (Pipe getrennt): ihre Freigaben fallen weg, ein Proxy ohne Nutzer schließt.</summary>
    public async Task CloseSessionAsync(BridgeSession session)
    {
        List<Socks5Server> stop = new();
        lock (_lock)
        {
            if (session.IsClosed) return;
            session.IsClosed = true;
            _sessions.Remove(session);
            foreach (var (port, count) in session.Leases)
                if (DropLeases(port, count) is { } server) stop.Add(server);
            session.Leases.Clear();
        }
        foreach (var server in stop) await server.DisposeAsync().ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        _host.Changed -= OnHostChanged;
        List<Socks5Server> stop;
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            stop = TakeAllProxies();
            foreach (var session in _sessions) session.IsClosed = true;
            _sessions.Clear();
        }
        foreach (var server in stop) await server.DisposeAsync().ConfigureAwait(false);
    }

    // ---------------- Operationen ----------------

    private async Task<BridgeReply> ExecuteAsync(BridgeSession session, BridgeRequest request)
    {
        if (request.Op != BridgeOps.Hello && !_host.IsEnabled) return new ErrorReply(BridgeErrors.Disabled) { Id = request.Id };
        BridgeReply reply;
        try
        {
            reply = request.Op switch
            {
                BridgeOps.Hello => new HelloReply(BridgeProtocol.Version, _appVersion, _host.IsEnabled),
                BridgeOps.Status => Status(),
                BridgeOps.Connect => await _host.ConnectCountryAsync(request.Country!).ConfigureAwait(false)
                    ? new OkReply()
                    : new ErrorReply(BridgeErrors.NoServer),
                BridgeOps.Assign => Assign(session, request.Country!),
                BridgeOps.Release => await ReleaseAsync(session, request.Port!.Value).ConfigureAwait(false),
                BridgeOps.KillSwitch => await SetKillSwitchAsync(request.On!.Value).ConfigureAwait(false),
                BridgeOps.Subscribe => Subscribe(session),
                _ => new ErrorReply(BridgeErrors.UnknownOp),
            };
        }
        catch (Exception ex)
        {
            // Fehler im Host oder beim Öffnen eines Proxys: protokollieren, die Konsole bekommt eine Fehlerantwort.
            _log?.Invoke($"Ratio Console: {request.Op} fehlgeschlagen: {ex.GetType().Name}: {ex.Message}");
            reply = new ErrorReply(BridgeErrors.Failed);
        }
        return reply with { Id = request.Id };
    }

    private StatusReply Status()
    {
        var connections = _host.Connections
            .Select(c => new ConnectionStatus(c.Id, c.Name, c.Country, BridgeProtocol.StateName(c.State), c.PublicIp))
            .ToList();
        List<(int Port, string Country)> proxies;
        lock (_lock) proxies = _proxies.Values.Select(p => (p.Server.Port, p.Country)).ToList();
        var proxyStatus = proxies.Select(p =>
        {
            var tunnel = _host.CurrentTunnelFor(p.Country);
            return new ProxyStatus(p.Port, p.Country, tunnel, tunnel == null ? StateDown : StateConnected);
        }).ToList();
        return new StatusReply(_host.KillSwitch, connections, proxyStatus);
    }

    /// <summary>Öffnet oder teilt den Proxy des Landes. Ohne verbundenen Server läuft er trotzdem und lehnt Verbindungen ab.</summary>
    private BridgeReply Assign(BridgeSession session, string country)
    {
        var connections = _host.Connections;
        if (!connections.Any(c => c.Country == country)) return new ErrorReply(BridgeErrors.NoServer);
        int port;
        lock (_lock)
        {
            if (session.IsClosed || _disposed) return new ErrorReply(BridgeErrors.Failed);
            // Noch einmal unter der Sperre: ist die Freigabe seit der Prüfung aus, kann StopAllProxies schon gelaufen sein,
            // und ein neuer Proxy bliebe offen. Entsteht er vorher, räumt das folgende StopAllProxies ihn mit ab.
            if (!_host.IsEnabled) return new ErrorReply(BridgeErrors.Disabled);
            if (!_proxies.TryGetValue(country, out var proxy))
            {
                proxy = new Proxy { Country = country, Server = StartProxy(country) };
                _proxies[country] = proxy;
            }
            proxy.Leases++;
            port = proxy.Server.Port;
            session.Leases[port] = session.Leases.GetValueOrDefault(port) + 1;
        }
        var tunnel = _host.CurrentTunnelFor(country);
        return new AssignReply(port, tunnel, PublicIpOf(connections, tunnel));
    }

    private Socks5Server StartProxy(string country)
    {
        var server = new Socks5Server(_host, _dns, () => _host.CurrentTunnelFor(country), _log);
        server.Start();
        return server;
    }

    private async Task<BridgeReply> ReleaseAsync(BridgeSession session, int port)
    {
        Socks5Server? stop;
        lock (_lock)
        {
            if (!session.Leases.TryGetValue(port, out var count)) return new ErrorReply(BridgeErrors.BadRequest);
            if (count > 1) session.Leases[port] = count - 1;
            else session.Leases.Remove(port);
            stop = DropLeases(port, 1);
        }
        if (stop != null) await stop.DisposeAsync().ConfigureAwait(false);
        return new OkReply();
    }

    /// <summary>Unter _lock: Freigaben abziehen; liefert den Proxy zurück, der damit keinen Nutzer mehr hat.</summary>
    private Socks5Server? DropLeases(int port, int count)
    {
        var proxy = _proxies.Values.FirstOrDefault(p => p.Server.Port == port);
        if (proxy == null) return null;
        proxy.Leases -= count;
        if (proxy.Leases > 0) return null;
        _proxies.Remove(proxy.Country);
        return proxy.Server;
    }

    /// <summary>Unter _lock: alle Proxys und Freigaben entfernen.</summary>
    private List<Socks5Server> TakeAllProxies()
    {
        var servers = _proxies.Values.Select(p => p.Server).ToList();
        _proxies.Clear();
        foreach (var session in _sessions) session.Leases.Clear();
        return servers;
    }

    private async Task<BridgeReply> SetKillSwitchAsync(bool on)
    {
        await _host.SetKillSwitchAsync(on).ConfigureAwait(false);
        return new KillSwitchReply(on);
    }

    private OkReply Subscribe(BridgeSession session)
    {
        lock (_lock) session.IsSubscribed = true;
        return new OkReply();
    }

    private static string? PublicIpOf(IReadOnlyList<BridgeConnectionInfo> connections, string? tunnelId) =>
        tunnelId == null ? null : connections.FirstOrDefault(c => c.Id == tunnelId)?.PublicIp;

    private IPAddress? FindDnsServer(string tunnelId) => _host.Connections.FirstOrDefault(c => c.Id == tunnelId)?.DnsServer;

    // ---------------- Ereignisse ----------------

    /// <summary>
    /// Changed kann aus jedem Thread kommen, auch während der Host eine eigene Sperre hält. Deshalb wird hier nur ein
    /// Durchlauf im Thread-Pool angestoßen; mehrere Änderungen kurz hintereinander fasst er zusammen.
    /// </summary>
    private void OnHostChanged()
    {
        if (Interlocked.Exchange(ref _changeQueued, 1) == 1) return;
        ThreadPool.QueueUserWorkItem(_ => PublishChanges());
    }

    private void PublishChanges()
    {
        try
        {
            lock (_changeLock)
            {
                Volatile.Write(ref _changeQueued, 0);
                var countries = ReadCountries();
                bool killSwitch = _host.KillSwitch;
                var events = CollectEvents(_lastCountries, countries, _lastKillSwitch, killSwitch);
                _lastCountries = countries;
                _lastKillSwitch = killSwitch;
                if (_host.IsEnabled) Broadcast(events);
                else StopAllProxies();
            }
        }
        catch (Exception ex)
        {
            // Läuft im Thread-Pool ohne Aufrufer: ein Fehler im Host darf Ratio VPN nicht beenden.
            _log?.Invoke($"Ratio Console: Ereignisse fehlgeschlagen: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private Dictionary<string, CountryView> ReadCountries()
    {
        var connections = _host.Connections;
        var countries = new Dictionary<string, CountryView>(StringComparer.Ordinal);
        foreach (var country in connections.Select(c => c.Country).Where(c => c.Length > 0).Distinct())
        {
            var tunnel = _host.CurrentTunnelFor(country);
            countries[country] = new CountryView(tunnel, PublicIpOf(connections, tunnel));
        }
        return countries;
    }

    private static List<BridgeEvent> CollectEvents(IReadOnlyDictionary<string, CountryView> before, IReadOnlyDictionary<string, CountryView> after,
        bool killSwitchBefore, bool killSwitchAfter)
    {
        var events = new List<BridgeEvent>();
        foreach (var country in before.Keys.Union(after.Keys).Order(StringComparer.Ordinal))
        {
            var old = before.GetValueOrDefault(country);
            var now = after.GetValueOrDefault(country);
            if (old.Tunnel != null && now.Tunnel == null) events.Add(new BridgeEvent(BridgeEvents.Down, country));
            else if (old.Tunnel == null && now.Tunnel != null) events.Add(new BridgeEvent(BridgeEvents.Up, country, now.Tunnel));
            else if (old.Tunnel != now.Tunnel) events.Add(new BridgeEvent(BridgeEvents.Failover, country, now.Tunnel));
            if (now.Tunnel != null && now.PublicIp != null && now.PublicIp != old.PublicIp)
                events.Add(new BridgeEvent(BridgeEvents.Ip, country, now.Tunnel, now.PublicIp));
        }
        if (killSwitchBefore != killSwitchAfter) events.Add(new BridgeEvent(BridgeEvents.KillSwitch, On: killSwitchAfter));
        return events;
    }

    private void Broadcast(List<BridgeEvent> events)
    {
        if (events.Count == 0) return;
        List<BridgeSession> targets;
        lock (_lock) targets = _sessions.Where(s => s.IsSubscribed).ToList();
        foreach (var ev in events)
        {
            var line = BridgeProtocol.Serialize(ev);
            foreach (var session in targets) _ = session.SendAsync(line);
        }
    }

    /// <summary>„Ratio Console erlauben“ wurde ausgeschaltet: kein Proxy darf weiterlaufen.</summary>
    private void StopAllProxies()
    {
        List<Socks5Server> stop;
        lock (_lock) stop = TakeAllProxies();
        foreach (var server in stop) _ = StopProxyAsync(server);
    }

    private async Task StopProxyAsync(Socks5Server server)
    {
        try
        {
            await server.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Läuft ohne Aufrufer: ein Fehler beim Schließen wird protokolliert statt verloren zu gehen.
            _log?.Invoke($"Ratio Console: Proxy {server.Port} ließ sich nicht schließen: {ex.Message}");
        }
    }
}
