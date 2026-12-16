using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using RatioVPN.Core.Bridge;
using RatioVPN.Core.Update;

/// <summary>Host für die Protokolltests: Verbindungen, Länderzuteilung und Kill-Switch lassen sich von außen setzen.</summary>
sealed class FakeBridgeHost : IBridgeHost
{
    private readonly object _lock = new();
    private List<BridgeConnectionInfo> _connections = new();
    public readonly ConcurrentDictionary<string, string> Current = new();
    public readonly ConcurrentQueue<string> ConnectCalls = new();
    public readonly FakePortRules Rules = new();

    public bool IsEnabled { get; set; } = true;
    public bool KillSwitch { get; set; } = true;
    /// <summary>Läuft bei jedem Lesen von <see cref="Connections"/> (Tests stellen damit Zwischenstände nach).</summary>
    public Action? ConnectionsRead;

    public IReadOnlyList<BridgeConnectionInfo> Connections
    {
        get
        {
            ConnectionsRead?.Invoke();
            lock (_lock) return _connections;
        }
    }

    public void SetConnections(params BridgeConnectionInfo[] connections)
    {
        lock (_lock) _connections = connections.ToList();
    }

    public Task<bool> ConnectCountryAsync(string country)
    {
        ConnectCalls.Enqueue(country);
        return Task.FromResult(Connections.Any(c => c.Country == country));
    }

    public string? CurrentTunnelFor(string country) => Current.TryGetValue(country, out var t) ? t : null;

    public Task SetKillSwitchAsync(bool on)
    {
        KillSwitch = on;
        return Task.CompletedTask;
    }

    public bool AddPortRule(byte protocol, ushort port, string tunnelId) => Rules.AddPortRule(protocol, port, tunnelId);

    public void RemovePortRule(byte protocol, ushort port) => Rules.RemovePortRule(protocol, port);

    public event Action? Changed;

    public void RaiseChanged() => Changed?.Invoke();
}

static partial class BridgeTests
{
    sealed class Pipe
    {
        public readonly BlockingCollection<string> Lines = new();
        public BridgeSession Session = null!;

        public Task Send(string line)
        {
            Lines.Add(line);
            return Task.CompletedTask;
        }

        public string? Next(int ms = 2000) => Lines.TryTake(out var line, ms) ? line : null;

        public void Clear()
        {
            while (Lines.TryTake(out _)) { }
        }
    }

    static Pipe Open(BridgeService service)
    {
        var pipe = new Pipe();
        pipe.Session = service.OpenSession(pipe.Send);
        return pipe;
    }

    static async Task<JsonElement> AskAsync(BridgeService service, Pipe pipe, string line)
    {
        await service.HandleLineAsync(pipe.Session, line);
        var reply = pipe.Next() ?? "{}";
        return JsonDocument.Parse(reply).RootElement.Clone();
    }

    static string Error(JsonElement e) => e.TryGetProperty("error", out var x) ? x.GetString() ?? "" : "";

    static bool IdIs(JsonElement e, long? id) => e.TryGetProperty("id", out var x)
        && (id == null ? x.ValueKind == JsonValueKind.Null : x.ValueKind == JsonValueKind.Number && x.GetInt64() == id);

    static bool Listening(int port)
    {
        try
        {
            using var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            s.Connect(IPAddress.Loopback, port);
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    static BridgeConnectionInfo Conn(string id, string country, BridgeConnectionState state = BridgeConnectionState.Connected, string? ip = null) =>
        new(id, id.ToUpperInvariant(), country, state, ip, IPAddress.Parse("10.2.0.1"));

    // ------------------------------------------------------------ Protokoll: Prüfung der Zeilen
    static async Task ProtocolParsing(Checker Check)
    {
        Console.WriteLine("Konsole – Pipe-Protokoll: Anfragen prüfen:");
        var host = new FakeBridgeHost();
        host.SetConnections(Conn("de-1", "DE", ip: "1.1.1.1"));
        await using var service = new BridgeService(host);
        var pipe = Open(service);

        await service.HandleLineAsync(pipe.Session, "{\"id\":1,\"op\":\"hello\"}");
        var line = pipe.Next();
        // Die App-Version kommt aus der Assembly; so bleibt der Test bei jedem Release gültig.
        var app = SemVer.Of(typeof(BridgeService).Assembly).ToString();
        Check("hello: Version, App-Version, freigegeben", line == $"{{\"id\":1,\"ok\":true,\"version\":1,\"app\":\"{app}\",\"enabled\":true}}", line);

        var r = await AskAsync(service, pipe, "{\"id\":2,\"op\":");
        Check("Kaputtes JSON → bad-request ohne ID", Error(r) == "bad-request" && IdIs(r, null) && r.GetProperty("ok").GetBoolean() == false);
        r = await AskAsync(service, pipe, "[1,2]");
        Check("Kein Objekt → bad-request", Error(r) == "bad-request" && IdIs(r, null));
        bool badIds = true;
        foreach (var bad in new[] { "{\"op\":\"status\"}", "{\"id\":\"1\",\"op\":\"status\"}", "{\"id\":-1,\"op\":\"status\"}", "{\"id\":1.5,\"op\":\"status\"}" })
        {
            r = await AskAsync(service, pipe, bad);
            badIds &= Error(r) == "bad-request" && IdIs(r, null);
        }
        Check("Fehlende, negative oder nicht ganzzahlige ID → bad-request", badIds);
        r = await AskAsync(service, pipe, "{\"id\":3,\"op\":5}");
        Check("op ist kein Text → bad-request mit ID", Error(r) == "bad-request" && IdIs(r, 3));
        r = await AskAsync(service, pipe, "{\"id\":4,\"op\":\"import\"}");
        Check("Unbekannte Operation → unknown-op mit ID", Error(r) == "unknown-op" && IdIs(r, 4));
        r = await AskAsync(service, pipe, "{\"id\":5,\"op\":\"status\",\"op\":\"assign\"}");
        Check("Doppelte Felder → bad-request", Error(r) == "bad-request");
        r = await AskAsync(service, pipe, "{\"id\":6,\"op\":\"status\",\"x\":[[[[[1]]]]]}");
        Check("Zu tief verschachtelt → bad-request", Error(r) == "bad-request");

        var tooLong = "{\"id\":7,\"op\":\"status\",\"pad\":\"" + new string('x', BridgeProtocol.MaxLineBytes) + "\"}";
        r = await AskAsync(service, pipe, tooLong);
        Check("Zeile über 64 KiB → too-long", Error(r) == "too-long" && IdIs(r, null));
        await service.RejectTooLongAsync(pipe.Session);
        Check("Vom Pipe-Server verworfene Zeile → too-long", pipe.Next() == "{\"id\":null,\"ok\":false,\"error\":\"too-long\"}");
        var umlauts = "{\"id\":8,\"op\":\"status\",\"pad\":\"" + new string('ü', BridgeProtocol.MaxLineBytes / 2) + "\"}";
        r = await AskAsync(service, pipe, umlauts);
        Check("Grenze zählt UTF-8-Bytes, nicht Zeichen", Error(r) == "too-long");

        string[] invalid =
        {
            "{\"id\":9,\"op\":\"assign\"}", "{\"id\":9,\"op\":\"assign\",\"country\":\"de\"}", "{\"id\":9,\"op\":\"assign\",\"country\":\"DEU\"}",
            "{\"id\":9,\"op\":\"connect\",\"country\":5}", "{\"id\":9,\"op\":\"connect\",\"country\":\"D1\"}",
            "{\"id\":9,\"op\":\"release\",\"port\":0}", "{\"id\":9,\"op\":\"release\",\"port\":65536}", "{\"id\":9,\"op\":\"release\",\"port\":\"80\"}",
            "{\"id\":9,\"op\":\"release\",\"port\":80.5}", "{\"id\":9,\"op\":\"release\"}",
            "{\"id\":9,\"op\":\"killswitch\",\"on\":\"true\"}", "{\"id\":9,\"op\":\"killswitch\",\"on\":1}", "{\"id\":9,\"op\":\"killswitch\"}",
        };
        var failedArgs = new List<string>();
        foreach (var bad in invalid)
        {
            r = await AskAsync(service, pipe, bad);
            if (Error(r) != "bad-request" || !IdIs(r, 9)) failedArgs.Add(bad);
        }
        Check("Falsche Typen und Werte (country ^[A-Z]{2}$, port 1–65535, on bool) → bad-request", failedArgs.Count == 0, string.Join(" ", failedArgs));
        r = await AskAsync(service, pipe, "{\"id\":10,\"op\":\"status\"}");
        Check("Nach Fehlern bleibt die Sitzung benutzbar", r.GetProperty("ok").GetBoolean() && IdIs(r, 10));
    }

    // ------------------------------------------------------------ Protokoll: Operationen
    static async Task ProtocolOperations(Checker Check)
    {
        Console.WriteLine("Konsole – Pipe-Protokoll: Operationen:");
        var host = new FakeBridgeHost();
        host.SetConnections(Conn("de-1", "DE", ip: "1.1.1.1"), Conn("de-2", "DE", BridgeConnectionState.Off), Conn("nl-1", "NL", BridgeConnectionState.Connecting));
        host.Current["DE"] = "de-1";
        await using var service = new BridgeService(host);
        var a = Open(service);
        var b = Open(service);

        var r = await AskAsync(service, a, "{\"id\":1,\"op\":\"status\"}");
        var conns = r.GetProperty("connections");
        Check("status: Kill-Switch und Verbindungen mit Land, Zustand und IP",
            r.GetProperty("killSwitch").GetBoolean() && conns.GetArrayLength() == 3
            && conns[0].GetProperty("id").GetString() == "de-1" && conns[0].GetProperty("name").GetString() == "DE-1"
            && conns[0].GetProperty("country").GetString() == "DE" && conns[0].GetProperty("state").GetString() == "connected"
            && conns[0].GetProperty("publicIp").GetString() == "1.1.1.1" && conns[1].GetProperty("state").GetString() == "off"
            && conns[2].GetProperty("state").GetString() == "connecting" && conns[2].GetProperty("publicIp").ValueKind == JsonValueKind.Null
            && r.GetProperty("proxies").GetArrayLength() == 0);

        r = await AskAsync(service, a, "{\"id\":2,\"op\":\"connect\",\"country\":\"NL\"}");
        Check("connect verbindet ein Land", r.GetProperty("ok").GetBoolean() && host.ConnectCalls.Contains("NL"));
        r = await AskAsync(service, a, "{\"id\":3,\"op\":\"connect\",\"country\":\"FR\"}");
        Check("connect ohne Server im Land → no-server", Error(r) == "no-server" && IdIs(r, 3));

        r = await AskAsync(service, a, "{\"id\":4,\"op\":\"assign\",\"country\":\"DE\"}");
        int port = r.GetProperty("port").GetInt32();
        Check("assign öffnet den Proxy des Landes (Port, Server, IP)", port > 0 && Listening(port)
            && r.GetProperty("tunnel").GetString() == "de-1" && r.GetProperty("publicIp").GetString() == "1.1.1.1");
        r = await AskAsync(service, b, "{\"id\":5,\"op\":\"assign\",\"country\":\"DE\"}");
        Check("Zweites assign desselben Landes teilt den Proxy", r.GetProperty("port").GetInt32() == port && service.ProxyPorts.Count == 1);
        r = await AskAsync(service, a, "{\"id\":6,\"op\":\"assign\",\"country\":\"DE\"}");
        Check("Auch dieselbe Sitzung bekommt denselben Port", r.GetProperty("port").GetInt32() == port);
        r = await AskAsync(service, a, "{\"id\":7,\"op\":\"status\"}");
        var proxy = r.GetProperty("proxies")[0];
        Check("status listet den Proxy", proxy.GetProperty("port").GetInt32() == port && proxy.GetProperty("country").GetString() == "DE"
            && proxy.GetProperty("tunnel").GetString() == "de-1" && proxy.GetProperty("state").GetString() == "connected");

        r = await AskAsync(service, a, "{\"id\":8,\"op\":\"assign\",\"country\":\"FR\"}");
        Check("assign ohne Server im Land → no-server", Error(r) == "no-server" && service.ProxyPorts.Count == 1);
        r = await AskAsync(service, a, "{\"id\":9,\"op\":\"assign\",\"country\":\"NL\"}");
        int nlPort = r.GetProperty("port").GetInt32();
        Check("assign ohne verbundenen Server: Proxy läuft, Server noch offen", nlPort != port && Listening(nlPort)
            && r.GetProperty("tunnel").ValueKind == JsonValueKind.Null && r.GetProperty("publicIp").ValueKind == JsonValueKind.Null);

        await AskAsync(service, a, $"{{\"id\":10,\"op\":\"release\",\"port\":{port}}}");
        r = await AskAsync(service, a, $"{{\"id\":11,\"op\":\"release\",\"port\":{port}}}");
        Check("release zählt herunter, der Proxy bleibt für die andere Sitzung", r.GetProperty("ok").GetBoolean() && Listening(port));
        r = await AskAsync(service, a, $"{{\"id\":12,\"op\":\"release\",\"port\":{port}}}");
        Check("release ohne eigene Freigabe → bad-request", Error(r) == "bad-request" && Listening(port));
        r = await AskAsync(service, b, $"{{\"id\":13,\"op\":\"release\",\"port\":{port}}}");
        Check("Letztes release schließt den Proxy", r.GetProperty("ok").GetBoolean() && !Listening(port) && !service.ProxyPorts.Contains(port));

        await service.CloseSessionAsync(a.Session);
        Check("Sitzung beenden gibt ihre Freigaben frei", !Listening(nlPort) && service.ProxyPorts.Count == 0);

        r = await AskAsync(service, b, "{\"id\":14,\"op\":\"killswitch\",\"on\":false}");
        Check("killswitch setzt den Kill-Switch von Ratio VPN", r.GetProperty("ok").GetBoolean() && !r.GetProperty("killSwitch").GetBoolean() && !host.KillSwitch);

        host.IsEnabled = false;
        r = await AskAsync(service, b, "{\"id\":15,\"op\":\"status\"}");
        bool allDisabled = Error(r) == "disabled" && IdIs(r, 15);
        foreach (var op in new[] { "{\"id\":16,\"op\":\"assign\",\"country\":\"DE\"}", "{\"id\":16,\"op\":\"subscribe\"}", "{\"id\":16,\"op\":\"killswitch\",\"on\":true}" })
            allDisabled &= Error(await AskAsync(service, b, op)) == "disabled";
        Check("Ohne Freigabe: alles außer hello → disabled", allDisabled && service.ProxyPorts.Count == 0 && !host.KillSwitch);
        r = await AskAsync(service, b, "{\"id\":17,\"op\":\"hello\"}");
        Check("hello meldet, dass die Freigabe aus ist", r.GetProperty("ok").GetBoolean() && !r.GetProperty("enabled").GetBoolean());
        host.IsEnabled = true;

        r = await AskAsync(service, b, "{\"id\":18,\"op\":\"assign\",\"country\":\"DE\"}");
        port = r.GetProperty("port").GetInt32();
        host.IsEnabled = false;
        host.RaiseChanged();
        Check("Freigabe ausgeschaltet → laufende Proxys schließen", await WaitForAsync(() => !Listening(port) && service.ProxyPorts.Count == 0, 3000));
        host.IsEnabled = true;

        host.ConnectionsRead = () => host.IsEnabled = false;
        r = await AskAsync(service, b, "{\"id\":19,\"op\":\"assign\",\"country\":\"DE\"}");
        host.ConnectionsRead = null;
        Check("Freigabe geht während assign aus → disabled, kein Proxy bleibt offen",
            Error(r) == "disabled" && IdIs(r, 19) && service.ProxyPorts.Count == 0, r.ToString());
        host.IsEnabled = true;

        r = await AskAsync(service, b, "{\"id\":20,\"op\":\"assign\",\"country\":\"DE\"}");
        port = r.GetProperty("port").GetInt32();
        await service.DisposeAsync();
        Check("Dienst beenden schließt alle Proxys", !Listening(port));
    }

    // ------------------------------------------------------------ Protokoll: Ereignisse
    static async Task ProtocolEvents(Checker Check)
    {
        Console.WriteLine("Konsole – Pipe-Protokoll: Ereignisse:");
        var host = new FakeBridgeHost();
        host.SetConnections(Conn("de-1", "DE", ip: "1.1.1.1"), Conn("de-2", "DE", ip: "2.2.2.2"), Conn("nl-1", "NL"));
        host.Current["DE"] = "de-1";
        await using var service = new BridgeService(host);
        var sub = Open(service);
        var quiet = Open(service);

        var r = await AskAsync(service, sub, "{\"id\":1,\"op\":\"subscribe\"}");
        Check("subscribe", r.GetProperty("ok").GetBoolean() && IdIs(r, 1));

        host.Current.TryRemove("DE", out _);
        host.RaiseChanged();
        Check("Kein verbundener Server mehr → down", sub.Next() == "{\"event\":\"down\",\"country\":\"DE\"}");

        host.Current["DE"] = "de-1";
        host.RaiseChanged();
        var up = sub.Next();
        var ip = sub.Next();
        Check("Wieder verbunden → up (mit Server) und ip", up == "{\"event\":\"up\",\"country\":\"DE\",\"tunnel\":\"de-1\"}"
            && ip == "{\"event\":\"ip\",\"country\":\"DE\",\"tunnel\":\"de-1\",\"publicIp\":\"1.1.1.1\"}", $"{up} {ip}");

        host.Current["DE"] = "de-2";
        host.RaiseChanged();
        var failover = sub.Next();
        ip = sub.Next();
        Check("Anderer Server im selben Land → failover, dann neue IP", failover == "{\"event\":\"failover\",\"country\":\"DE\",\"tunnel\":\"de-2\"}"
            && ip == "{\"event\":\"ip\",\"country\":\"DE\",\"tunnel\":\"de-2\",\"publicIp\":\"2.2.2.2\"}", $"{failover} {ip}");

        host.SetConnections(Conn("de-1", "DE", ip: "1.1.1.1"), Conn("de-2", "DE", ip: "3.3.3.3"), Conn("nl-1", "NL"));
        host.RaiseChanged();
        ip = sub.Next();
        Check("Neue öffentliche IP desselben Servers → ip", ip == "{\"event\":\"ip\",\"country\":\"DE\",\"tunnel\":\"de-2\",\"publicIp\":\"3.3.3.3\"}", ip);

        host.KillSwitch = false;
        host.RaiseChanged();
        var ks = sub.Next();
        Check("Kill-Switch geändert → killswitch", ks == "{\"event\":\"killswitch\",\"on\":false}", ks);

        host.RaiseChanged();
        Check("Ohne Änderung kein Ereignis", sub.Next(300) == null);
        Check("Ohne subscribe keine Ereignisse", quiet.Next(100) == null);

        host.IsEnabled = false;
        host.Current.TryRemove("DE", out _);
        host.RaiseChanged();
        Check("Ohne Freigabe keine Ereignisse", sub.Next(300) == null);
        host.IsEnabled = true;
        host.RaiseChanged();
        Check("Zustand wird trotzdem fortgeschrieben (kein veraltetes down später)", sub.Next(300) == null);

        var order = new List<string>();
        var ordered = service.OpenSession(async line =>
        {
            if (line.StartsWith("{\"id\":2,")) await Task.Delay(100);
            lock (order) order.Add(line);
        });
        var first = service.HandleLineAsync(ordered, "{\"id\":2,\"op\":\"status\"}");
        var second = service.HandleLineAsync(ordered, "{\"id\":3,\"op\":\"hello\"}");
        await Task.WhenAll(first, second);
        Check("Zeilen einer Sitzung gehen in Reihenfolge hinaus, auch wenn das Schreiben dauert",
            order.Count == 2 && order[0].StartsWith("{\"id\":2,") && order[1].StartsWith("{\"id\":3,"), string.Join(" | ", order));

        var log = new ConcurrentQueue<string>();
        await using var logged = new BridgeService(host, log.Enqueue);
        int calls = 0;
        var broken = logged.OpenSession(_ =>
        {
            Interlocked.Increment(ref calls);
            throw new IOException("Pipe geschlossen");
        });
        bool threw = false;
        try
        {
            await logged.HandleLineAsync(broken, "{\"id\":1,\"op\":\"hello\"}");
            await logged.HandleLineAsync(broken, "{\"id\":2,\"op\":\"hello\"}");
        }
        catch (IOException) { threw = true; }
        Check("Abgerissene Pipe: kein Fehler nach außen, einmal protokolliert, danach kein Schreibversuch mehr",
            !threw && calls == 1 && log.Count == 1, $"{threw} {calls} {log.Count}");
    }
}
