using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using RatioVPN.Core;
using RatioVPN.Core.Bridge;
using RatioVPN.Core.Settings;
using RatioVPN.Core.WireGuard;

/// <summary>Ratio VPN für den BridgeHost: Verbindungen lassen sich von außen setzen, Aufrufe werden mitgeschrieben.</summary>
sealed class FakeBridgeController : IBridgeController
{
    public readonly ConcurrentQueue<string> Connects = new();
    public readonly FakePortRules Rules = new();
    public List<BridgeTunnel> Tunnels = new();
    public bool ThrowOnRead;

    public bool BridgeEnabled { get; set; } = true;

    public bool KillSwitch { get; set; } = true;

    public IReadOnlyList<BridgeTunnel> ReadTunnels() =>
        ThrowOnRead ? throw new InvalidOperationException("kaputt") : Tunnels.ToList();

    public void Connect(string tunnelId) => Connects.Enqueue(tunnelId);

    public bool AddPortRule(byte protocol, ushort port, string tunnelId) => Rules.AddPortRule(protocol, port, tunnelId);

    public void RemovePortRule(byte protocol, ushort port) => Rules.RemovePortRule(protocol, port);

    public event Action? Changed;

    public void RaiseChanged() => Changed?.Invoke();

    /// <summary>Verbindung ersetzen (Records sind unveränderlich).</summary>
    public void Update(string id, Func<BridgeTunnel, BridgeTunnel> change) =>
        Tunnels = Tunnels.Select(t => t.Id == id ? change(t) : t).ToList();
}

/// <summary>Takt ohne Thread: Aufträge laufen sofort, Durchläufe löst der Test aus.</summary>
sealed class InlineLoop : IControllerLoop
{
    public int Posts;

    public Task<T> InvokeAsync<T>(Func<T> action) => Task.FromResult(action());

    public void Post(Action action)
    {
        Posts++;
        action();
    }

    public event Action? Stepped;

    public void Step() => Stepped?.Invoke();
}

/// <summary>Ein eigener Thread als Synchronisationskontext (wie der UI-Thread der Oberfläche).</summary>
sealed class SingleThreadContext : SynchronizationContext, IDisposable
{
    private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = new();
    public readonly Thread Thread;

    public SingleThreadContext()
    {
        Thread = new Thread(() =>
        {
            foreach (var (callback, state) in _queue.GetConsumingEnumerable()) callback(state);
        }) { IsBackground = true };
        Thread.Start();
    }

    public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

    public void Dispose() => _queue.CompleteAdding();
}

static partial class BridgeTests
{
    static BridgeTunnel Tunnel(string id, string country = "DE", bool confirmed = true, bool ready = true, bool enabled = true,
        bool running = true, TunnelState state = TunnelState.Connected, bool inUse = false, int failures = 0, string? ip = null) =>
        new(id, id, country, confirmed, enabled, running, state, ready, inUse, failures, ip, IPAddress.Parse("10.2.0.1"));

    // ------------------------------------------------------------ Wahl des Servers je Land
    static void HostChoice(Checker Check)
    {
        Console.WriteLine("Konsole – Server je Land:");
        var list = new List<BridgeTunnel> { Tunnel("DE-2"), Tunnel("DE-1"), Tunnel("NL-1", "NL") };
        Check("Bereiter Server mit bestätigtem Land, nach Name", BridgeTunnelChoice.Current(list, "DE", null) == "DE-1");
        Check("Ein anderes Land zählt nicht", BridgeTunnelChoice.Current(list, "FR", null) == null);
        Check("Bisheriger Server bleibt, solange er bereit ist", BridgeTunnelChoice.Current(list, "DE", "DE-2") == "DE-2");
        list[0] = Tunnel("DE-2", ready: false, state: TunnelState.Error);
        Check("Fällt er aus, kommt der nächste bereite (Failover)", BridgeTunnelChoice.Current(list, "DE", "DE-2") == "DE-1");
        var unconfirmed = new List<BridgeTunnel> { Tunnel("DE-1", confirmed: false) };
        Check("Gemerktes, nicht bestätigtes Land wird nicht genommen", BridgeTunnelChoice.Current(unconfirmed, "DE", null) == null);
        var notReady = new List<BridgeTunnel> { Tunnel("DE-1", ready: false, state: TunnelState.Connecting) };
        Check("Kein bereiter Server → null", BridgeTunnelChoice.Current(notReady, "DE", "DE-1") == null);
        var ranked = new List<BridgeTunnel> { Tunnel("DE-A", inUse: true), Tunnel("DE-B", failures: 3), Tunnel("DE-C", failures: 1) };
        Check("Vorrang: ohne Programmregel, dann wenig Ausfälle", BridgeTunnelChoice.Current(ranked, "DE", null) == "DE-C");
        Check("Mit Programmregel nur, wenn kein anderer bereit ist",
            BridgeTunnelChoice.Current(new List<BridgeTunnel> { Tunnel("DE-A", inUse: true) }, "DE", null) == "DE-A");

        var connect = new List<BridgeTunnel>
        {
            Tunnel("DE-1", enabled: false, running: false, state: TunnelState.Stopped, ready: false),
            Tunnel("DE-2", running: true, state: TunnelState.Connecting, ready: false, inUse: true),
        };
        Check("connect: ein Server, der schon hochfährt, geht vor", BridgeTunnelChoice.ToConnect(connect, "DE")?.Id == "DE-2");
        connect[1] = connect[1] with { State = TunnelState.Error };
        Check("connect: sonst bevorzugt einer ohne Programmregel", BridgeTunnelChoice.ToConnect(connect, "DE")?.Id == "DE-1");
        var confirmedFirst = new List<BridgeTunnel>
        {
            Tunnel("DE-1", confirmed: false, running: false, ready: false, state: TunnelState.Stopped),
            Tunnel("DE-2", running: false, ready: false, state: TunnelState.Stopped, failures: 5),
        };
        Check("connect: bestätigtes Land vor wenig Ausfällen", BridgeTunnelChoice.ToConnect(confirmedFirst, "DE")?.Id == "DE-2");
        Check("connect: Land ohne Server → null", BridgeTunnelChoice.ToConnect(connect, "FR") == null);

        Check("Zustand: aus / verbunden / verbindet / ausgefallen",
            BridgeTunnelChoice.StateOf(Tunnel("a", enabled: false, ready: false)) == BridgeConnectionState.Off
            && BridgeTunnelChoice.StateOf(Tunnel("b")) == BridgeConnectionState.Connected
            && BridgeTunnelChoice.StateOf(Tunnel("c", ready: false, state: TunnelState.Connecting)) == BridgeConnectionState.Connecting
            && BridgeTunnelChoice.StateOf(Tunnel("d", ready: false, state: TunnelState.Error)) == BridgeConnectionState.Down
            && BridgeTunnelChoice.StateOf(Tunnel("e", ready: false, running: false, state: TunnelState.Stopped)) == BridgeConnectionState.Down
            && BridgeTunnelChoice.StateOf(Tunnel("f", ready: false, state: TunnelState.Connected)) == BridgeConnectionState.Down);
    }

    // ------------------------------------------------------------ BridgeHost
    static async Task HostState(Checker Check)
    {
        Console.WriteLine("Konsole – BridgeHost:");
        var controller = new FakeBridgeController { BridgeEnabled = false };
        controller.Tunnels = new List<BridgeTunnel> { Tunnel("DE-1", ip: "185.1.1.1"), Tunnel("DE-2", ip: "185.1.1.2"), Tunnel("XX", country: "") };
        var loop = new InlineLoop();
        var logs = new ConcurrentQueue<string>();
        using var host = new BridgeHost(controller, loop, logs.Enqueue);
        int changes = 0;
        host.Changed += () => changes++;

        Check("Ohne Freigabe: keine Verbindungen, kein Server", host.Connections.Count == 0 && host.CurrentTunnelFor("DE") == null && !host.IsEnabled);
        loop.Step();
        Check("Ohne Freigabe: der Takt meldet nichts", changes == 0);

        controller.BridgeEnabled = true;
        controller.RaiseChanged();
        Check("Freigabe an: Änderung über den Takt-Thread, Abbild gefüllt",
            changes == 1 && loop.Posts >= 2 && host.Connections.Count == 3 && host.CurrentTunnelFor("DE") == "DE-1", $"changes={changes}");
        var first = host.Connections[0];
        Check("Verbindung: Land, Zustand, IP und DNS-Server",
            first.Id == "DE-1" && first.Country == "DE" && first.State == BridgeConnectionState.Connected && first.PublicIp == "185.1.1.1"
            && Equals(first.DnsServer, IPAddress.Parse("10.2.0.1")));
        Check("Verbindung ohne Land hat keinen aktuellen Server", host.CurrentTunnelFor("") == null);
        loop.Step();
        Check("Ohne Änderung keine Meldung", changes == 1);

        controller.Update("DE-1", t => t with { Ready = false, State = TunnelState.Error });
        loop.Step();
        Check("Ausfall: nächster Server des Landes, eine Meldung", host.CurrentTunnelFor("DE") == "DE-2" && changes == 2);
        controller.Update("DE-1", t => t with { Ready = true, State = TunnelState.Connected });
        loop.Step();
        Check("Erholt sich der alte, bleibt der neue (nur der Zustand ändert sich)", host.CurrentTunnelFor("DE") == "DE-2" && changes == 3);

        controller.KillSwitch = false;
        loop.Step();
        Check("Kill-Switch-Änderung wird gemeldet", changes == 4 && !host.KillSwitch);
        await host.SetKillSwitchAsync(true);
        Check("Kill-Switch setzen läuft über den Takt-Thread", controller.KillSwitch);

        Check("connect: Land ohne Server → false", !await host.ConnectCountryAsync("FR") && controller.Connects.IsEmpty);
        Check("connect: Land mit bereitem Server → nichts einzuschalten", await host.ConnectCountryAsync("DE") && controller.Connects.IsEmpty);
        controller.Tunnels.Add(Tunnel("NL-1", "NL", enabled: false, running: false, ready: false, state: TunnelState.Stopped));
        controller.Tunnels.Add(Tunnel("NL-2", "NL", running: false, ready: false, state: TunnelState.Stopped, inUse: true));
        Check("connect: schaltet einen Server ohne Programmregel ein", await host.ConnectCountryAsync("NL") && controller.Connects.SequenceEqual(new[] { "NL-1" }),
            string.Join(",", controller.Connects));
        controller.Update("NL-2", t => t with { Running = true, State = TunnelState.Connecting });
        Check("connect: fährt schon einer hoch, wird kein weiterer eingeschaltet",
            await host.ConnectCountryAsync("NL") && controller.Connects.Count == 1);

        Check("Port-Regeln gehen an Ratio VPN", host.AddPortRule(6, 50000, "DE-2") && controller.Rules.Saw("+6:50000:DE-2"));
        host.RemovePortRule(6, 50000);
        Check("Port-Regel freigeben geht an Ratio VPN", controller.Rules.Saw("-6:50000"));

        controller.ThrowOnRead = true;
        loop.Step();
        Check("Fehler beim Lesen: protokolliert, Abbild bleibt", logs.Any(l => l.Contains("Stand nicht lesbar")) && host.CurrentTunnelFor("DE") == "DE-2");
        controller.ThrowOnRead = false;

        controller.BridgeEnabled = false;
        loop.Step();
        Check("Freigabe aus: Abbild leer, Änderung gemeldet", host.Connections.Count == 0 && host.CurrentTunnelFor("DE") == null && changes >= 5);
        host.Dispose();
        int before = changes;
        controller.BridgeEnabled = true;
        controller.RaiseChanged();
        loop.Step();
        Check("Nach Dispose hört der Host nicht mehr zu", changes == before);
    }

    /// <summary>BridgeHost und BridgeService zusammen: Proxy je Land, Ereignisse beim Ausfall.</summary>
    static async Task HostWithService(Checker Check)
    {
        Console.WriteLine("Konsole – BridgeHost mit Protokoll:");
        var controller = new FakeBridgeController();
        controller.Tunnels = new List<BridgeTunnel> { Tunnel("DE-1", ip: "185.1.1.1"), Tunnel("DE-2", ip: "185.1.1.2") };
        var loop = new InlineLoop();
        using var host = new BridgeHost(controller, loop);
        await using var service = new BridgeService(host);
        var pipe = Open(service);
        var assign = await AskAsync(service, pipe, "{\"id\":1,\"op\":\"assign\",\"country\":\"DE\"}");
        Check("assign: Proxy mit aktuellem Server und dessen IP",
            assign.GetProperty("ok").GetBoolean() && assign.GetProperty("tunnel").GetString() == "DE-1" && assign.GetProperty("publicIp").GetString() == "185.1.1.1");
        await AskAsync(service, pipe, "{\"id\":2,\"op\":\"subscribe\"}");
        controller.Update("DE-1", t => t with { Ready = false, State = TunnelState.Error });
        loop.Step();
        var failover = pipe.Next();
        var ip = pipe.Next();
        Check("Ausfall: failover-Ereignis auf den anderen Server, dann seine IP",
            failover == "{\"event\":\"failover\",\"country\":\"DE\",\"tunnel\":\"DE-2\"}"
            && ip == "{\"event\":\"ip\",\"country\":\"DE\",\"tunnel\":\"DE-2\",\"publicIp\":\"185.1.1.2\"}", $"{failover} {ip}");
        controller.Update("DE-2", t => t with { Ready = false, State = TunnelState.Error });
        loop.Step();
        Check("Kein Server mehr bereit: down-Ereignis", pipe.Next() == "{\"event\":\"down\",\"country\":\"DE\"}");
        var status = await AskAsync(service, pipe, "{\"id\":3,\"op\":\"status\"}");
        var connections = status.GetProperty("connections").EnumerateArray().Select(c => c.GetProperty("state").GetString()).ToList();
        var proxy = status.GetProperty("proxies")[0];
        Check("status: beide Verbindungen ausgefallen, Proxy ohne Server",
            connections.SequenceEqual(new[] { "down", "down" }) && proxy.GetProperty("state").GetString() == "down"
            && proxy.GetProperty("tunnel").ValueKind == JsonValueKind.Null);
        await service.CloseSessionAsync(pipe.Session);
        Check("Sitzung zu: Proxy geschlossen", service.ProxyPorts.Count == 0);
    }

    // ------------------------------------------------------------ VpnBridgeController auf dem echten Controller
    static void ControllerView(Checker Check)
    {
        Console.WriteLine("Konsole – Sicht auf Ratio VPN:");
        var dir = Path.Combine(Path.GetTempPath(), "ratiovpn-test-" + Guid.NewGuid().ToString("N"));
        var c = new VpnController(new SettingsStore(Path.Combine(dir, "settings.json")), new PlainProtector(), new FakeLookup(), null);
        try
        {
            c.Start();
            var de = c.ImportConfig("DE.conf", DnsTests.DnsConf());
            var nl = c.ImportConfig("NL.conf", DnsTests.DnsConf("", allowed: "10.0.0.0/8"));
            c.SetCountryOverride(de.Id, "DE");
            c.Settings.Tunnels.First(e => e.Id == nl.Id).DetectedCountry = "NL";
            c.Settings.Tunnels.First(e => e.Id == de.Id).LastPublicIp = "185.1.1.1";
            c.SetTunnelEnabled(nl.Id, false);
            c.AssignProgram(@"C:\Chrome\chrome.exe", "Chrome", de.Id);
            var view = new VpnBridgeController(c, new AutoPilot(c));
            var tunnels = view.ReadTunnels();
            var a = tunnels.First(t => t.Id == de.Id);
            var b = tunnels.First(t => t.Id == nl.Id);
            Check("Von Hand gesetztes Land gilt sofort, erkanntes erst nach Bestätigung",
                a.Country == "DE" && a.CountryConfirmed && b.Country == "NL" && !b.CountryConfirmed);
            Check("Programmregel, IP und DNS-Server des Tunnels", a.InUse && !b.InUse && a.PublicIp == "185.1.1.1" && b.PublicIp == null
                && Equals(a.DnsServer, IPAddress.Parse("10.2.0.1")) && b.DnsServer == null);
            Check("Getrennte Verbindung ist aus, nicht bereit", !b.Enabled && !b.Running && !b.Ready && b.State == TunnelState.Stopped);

            int changes = 0;
            view.Changed += () => changes++;
            Check("Freigabe ist anfangs aus", !view.BridgeEnabled);
            c.SetConsoleBridgeEnabled(true);
            Check("Freigabe einschalten: gespeichert und gemeldet", view.BridgeEnabled && changes == 1
                && new SettingsStore(Path.Combine(dir, "settings.json")).Load().ConsoleBridgeEnabled);
            view.KillSwitch = false;
            Check("Kill-Switch über die Sicht", !c.KillSwitch && !c.Engine.KillSwitch);
            view.Connect(nl.Id);
            Check("Verbinden schaltet eine getrennte Verbindung ein", c.IsEnabled(nl.Id));
        }
        finally
        {
            c.Dispose();
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    // ------------------------------------------------------------ Takt
    static async Task Loop(Checker Check)
    {
        Console.WriteLine("Takt ohne Fenster (ControllerLoop):");
        var dir = Path.Combine(Path.GetTempPath(), "ratiovpn-test-" + Guid.NewGuid().ToString("N"));
        var c = new VpnController(new SettingsStore(Path.Combine(dir, "settings.json")), new PlainProtector(), new FakeLookup(), null);
        c.Start();
        using var context = new SingleThreadContext();
        var logs = new ConcurrentQueue<string>();
        var scanThreads = new ConcurrentQueue<int>();
        bool failScan = false;
        int running = 0, overlaps = 0;
        SystemSnapshot Scan(IReadOnlyCollection<string> names)
        {
            if (Interlocked.Increment(ref running) > 1) Interlocked.Increment(ref overlaps);
            scanThreads.Enqueue(Environment.CurrentManagedThreadId);
            Thread.Sleep(20);
            Interlocked.Decrement(ref running);
            if (failScan) throw new InvalidOperationException("Scan kaputt");
            return new SystemSnapshot(Array.Empty<WindowInfo>(), Array.Empty<ProcessInfo>());
        }
        var loop = new ControllerLoop(c, Scan, new FakeDnsSystem(), checkPublicIps: false, context, logs.Enqueue);
        try
        {
            int steps = 0;
            loop.Stepped += () => Interlocked.Increment(ref steps);
            Check("Besitzt Automatik, Länder-Zuteiler und DNS-Wahl; IP-Prüfung abschaltbar",
                loop.AutoPilot != null && loop.Countries != null && loop.Dns != null && loop.IpChecks == null);
            loop.Start();
            Check("Erster Durchlauf nach dem Intervall, im Kontext-Thread",
                WaitFor(() => steps >= 1, 6000) && scanThreads.All(id => id == context.Thread.ManagedThreadId) && loop.LastSnapshot != null);
            int threadId = await loop.InvokeAsync(() => Environment.CurrentManagedThreadId);
            Check("Aufträge von außen laufen im Kontext-Thread", threadId == context.Thread.ManagedThreadId);
            bool thrown = false;
            try { await loop.InvokeAsync<int>(() => throw new InvalidOperationException("Auftrag")); }
            catch (InvalidOperationException) { thrown = true; }
            Check("Fehler eines Auftrags erreicht den Aufrufer", thrown);

            failScan = true;
            int before = steps;
            await loop.InvokeAsync(() =>
            {
                loop.Step();
                return true;
            });
            Check("Fehler im Durchlauf: protokolliert, Oberfläche wird trotzdem benachrichtigt",
                steps == before + 1 && logs.Any(l => l.StartsWith("Automatik: ") && l.Contains("Scan kaputt")));
            failScan = false;
            Check("Durchläufe überlappen nie", overlaps == 0);

            loop.Dispose();
            int afterDispose = steps;
            bool disposed = false;
            try { await loop.InvokeAsync(() => 1); }
            catch (ObjectDisposedException) { disposed = true; }
            Thread.Sleep(2500);
            Check("Nach Dispose: kein Takt mehr, Aufträge werden abgelehnt", steps == afterDispose && disposed, $"{steps} {afterDispose}");
        }
        finally
        {
            loop.Dispose();
            c.Dispose();
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }

        var c2 = new VpnController(new SettingsStore(Path.Combine(dir + "-2", "settings.json")), new PlainProtector(), new FakeLookup(), null);
        c2.Start();
        using var poolLoop = new ControllerLoop(c2, _ => new SystemSnapshot(Array.Empty<WindowInfo>(), Array.Empty<ProcessInfo>()),
            new FakeDnsSystem(), checkPublicIps: false, context: null, log: null);
        int inside = 0, clashes = 0;
        var jobs = Enumerable.Range(0, 20).Select(_ => poolLoop.InvokeAsync(() =>
        {
            if (Interlocked.Increment(ref inside) > 1) Interlocked.Increment(ref clashes);
            Thread.Sleep(2);
            Interlocked.Decrement(ref inside);
            return true;
        })).ToList();
        await Task.WhenAll(jobs);
        Check("Ohne Kontext: Aufträge laufen nacheinander im Thread-Pool", clashes == 0 && jobs.All(j => j.Result));
        c2.Dispose();
        try { Directory.Delete(dir + "-2", true); } catch (IOException) { }
    }

    static bool WaitFor(Func<bool> condition, int ms)
    {
        var until = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < until)
        {
            if (condition()) return true;
            Thread.Sleep(10);
        }
        return condition();
    }
}
