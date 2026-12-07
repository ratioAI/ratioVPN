using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using RatioVPN.App;
using RatioVPN.Core;
using RatioVPN.Core.Crypto;
using RatioVPN.Core.Routing;
using RatioVPN.Core.Settings;
using RatioVPN.Core.Stats;
using RatioVPN.Core.WireGuard;

namespace RatioVPN.Preview;


/// <summary>
/// Demo-Zustand für die Vorschau: eigener Temp-Ordner, Verbindungen nur zu 127.0.0.1 (kein Netzverkehr),
/// Hilfsprozesse als „Minecraft-Fenster“, erfundene IPs und Statistik.
/// </summary>
internal sealed class DemoData : IDisposable
{
    private static string T(string key, params object?[] args) => RatioVPN.Core.L10n.L.T(key, args);

    public static readonly string[] TunnelNames =
    {
        "ratioAI1-DE-571", "wg-DE-392", "wg-DE-792", "wg-DE-671", "wg-DE-820", "wg-DE-796",
        "wg-DE-920", "wg-DE-824", "wg-DE-275", "wg-DE-328", "wg-DE-524",
        "wg-IN-17", "wg-IN-42", "wg-NL-12",
    };

    public const string JavaPath = @"C:\Users\demo\AppData\Roaming\ratio\RatioLauncher\meta\java\zulu_25\bin\javaw.exe";

    private readonly string _dir;
    private readonly List<Process> _helpers = new();

    public VpnController Controller { get; }
    public ShellOptions Options { get; }
    public StatsStore Stats { get; }
    public SystemSnapshot Snapshot { get; }
    public IReadOnlyList<WgTunnel> Tunnels { get; }

    public DemoData()
    {
        _dir = Path.Combine(Path.GetTempPath(), "ratiovpn-preview-" + Guid.NewGuid().ToString("N"));
        Controller = new VpnController(new SettingsStore(Path.Combine(_dir, "settings.json")), new PlainProtector(), new NoLookup(), null);
        Controller.Start();

        var tunnels = new List<WgTunnel>();
        for (int i = 0; i < TunnelNames.Length; i++)
            tunnels.Add(Controller.ImportConfig(TunnelNames[i] + ".conf", Conf(51820 + i)));
        Tunnels = tunnels;
        foreach (var t in tunnels)
        {
            t.Start(); // nur 127.0.0.1
            t.ForceStateForTest(t.Name == "wg-DE-671" ? TunnelState.Error : TunnelState.Connected);
        }
        for (int i = 0; i < tunnels.Count; i++)
        {
            var entry = Controller.Settings.Tunnels.First(e => e.Id == tunnels[i].Id);
            entry.LastPublicIp = tunnels[i].Name is "wg-DE-820" or "wg-DE-796" ? "185.107.56.77" : $"185.107.{56 + i % 3}.{12 + i * 17}";
            entry.LastPublicIpAt = DateTime.Now.AddMinutes(-i * 7);
        }

        for (int i = 0; i < 3; i++) _helpers.Add(StartHelper());
        Snapshot = new SystemSnapshot(
            new List<WindowInfo>
            {
                new(_helpers[0].Id, JavaPath, "Minecraft* 26.2"),
                new(_helpers[1].Id, JavaPath, "Minecraft* 26.2 | NRC 26.2"),
                new(_helpers[2].Id, JavaPath, "Minecraft* 26.2 - Multiplayer (3rd-party Server)"),
                new(4242424, @"C:\Program Files\Google\Chrome\Application\chrome.exe", "How to get UNLIMITED Dried Kelp Blocks | Minecraft* 26.2 – YouTube"),
            },
            Array.Empty<ProcessInfo>());

        // Länderwahl: Chrome soll über Indien gehen (z. B. für Flugpreise)
        Controller.AssignProgramCountry(@"C:\Program Files\Google\Chrome\Application\chrome.exe", "Google Chrome", "IN");

        Stats = new StatsStore(Path.Combine(_dir, "statistik.jsonl"));
        FillStats(Stats);

        // DNS über den niederländischen Server (fest gewählt, damit die Vorschau immer dasselbe zeigt)
        Controller.SetDnsMode(tunnels.First(t => t.Name == "wg-NL-12").Id);

        Options = new ShellOptions(_ => Snapshot, QueryAutostart: false, EnableIpChecks: false, Stats: Stats, DnsSystem: new DemoDnsSystem(),
            DnsQueries: Queries);
    }

    /// <summary>Vorschau: gefälschte Namensanfragen für die Vorschlagskarte.</summary>
    public DemoQueries Queries { get; } = new();

    /// <summary>Chrome (über Indien) ruft netflix.com auf → Vorschlag „ohne VPN“, unabhängig von der Region des Rechners.</summary>
    public void SendDemoQueries() => Queries.Send(NoLookup.ChromePid, "www.netflix.com");

    public sealed class DemoQueries : RatioVPN.Core.Countries.IDnsQuerySource
    {
        public event Action<int, string>? Query;
        public void Send(int pid, string name) => Query?.Invoke(pid, name);
    }

    /// <summary>Vorschau: kein echter Windows-Dienst, nichts wird umgeleitet oder geleert.</summary>
    private sealed class DemoDnsSystem : RatioVPN.Core.Dns.IDnsSystem
    {
        public int? DnscachePid() => null;
        public void FlushCache() { }
        public IReadOnlyCollection<string> AdapterSuffixes() => Array.Empty<string>();
        public IReadOnlyCollection<System.Net.IPAddress> DirectDnsServers() => Array.Empty<System.Net.IPAddress>();
        public int NetworkVersion => 0;
    }

    /// <summary>Land jeder Verbindung als in dieser Sitzung geprüft eintragen (wie nach der IP-Prüfung).</summary>
    public void ConfirmCountries(AutoPilot ap)
    {
        foreach (var t in Tunnels)
        {
            var e = Controller.Settings.Tunnels.First(x => x.Id == t.Id);
            var country = t.Name.Contains("-IN-") ? "IN" : t.Name.Contains("-NL-") ? "NL" : "DE";
            ap.ReportPublicIp(t.Id, e.LastPublicIp, country);
        }
    }

    /// <summary>Nur Vorschau: Latenzen, Live-Kurven und Ereignisse wie im echten Betrieb.</summary>
    public void Decorate(MainViewModel vm)
    {
        for (int i = 0; i < Tunnels.Count; i++) Tunnels[i].SetHandshakeRttForTest(TimeSpan.FromMilliseconds(16 + i * 3 % 19));
        vm.RefreshFast();
        var rates = new[] { "↓ 86.4 KB/s   ↑ 9.1 KB/s", "↓ 41.0 KB/s   ↑ 4.7 KB/s", "↓ 132.8 KB/s   ↑ 15.2 KB/s" };
        int n = 0;
        foreach (var tile in vm.Cockpit.Tiles.ToList())
        {
            var wave = Enumerable.Range(0, 60).Select(x =>
                40_000 + 25_000 * Math.Sin((x + n * 9) / 5.0) + 12_000 * Math.Sin((x + n * 4) / 1.7) + (x % (17 + n * 3) == 0 ? 60_000 : 0)).ToArray();
            vm.Cockpit.SeedHistory(tile.Key, wave, rates[n % rates.Length]);
            n++;
        }
        var now = DateTime.Now;
        vm.Cockpit.AddEvent(new AutoPilotEvent(now.AddMinutes(-94), T("autopilot.found", T("autopilot.processLabel", "Minecraft* 26.2", 18368), "ratioAI1-DE-571"), false, AutoPilotEventKind.Assigned));
        vm.Cockpit.AddEvent(new AutoPilotEvent(now.AddMinutes(-61), T("autopilot.tunnelDown", "wg-DE-671"), false, AutoPilotEventKind.TunnelDown));
        vm.Cockpit.AddEvent(new AutoPilotEvent(now.AddMinutes(-61), T("autopilot.switched", T("autopilot.processLabel", "Minecraft* 26.2 | NRC 26.2", 26204), "wg-DE-671", "wg-DE-275"), true, AutoPilotEventKind.Switched));
        vm.Cockpit.AddEvent(new AutoPilotEvent(now.AddMinutes(-33), T("autopilot.sameIp", T("autopilot.and", "wg-DE-820", "wg-DE-796"), "185.107.56.77"), true, AutoPilotEventKind.DuplicateIp));
        vm.Cockpit.AddEvent(new AutoPilotEvent(now.AddMinutes(-7), T("autopilot.kicked", T("autopilot.processLabel", "Minecraft* 26.2 - Multiplayer", 33348)), true, AutoPilotEventKind.Kicked));
        vm.Cockpit.AddEvent(new AutoPilotEvent(now.AddMinutes(-6), T("autopilot.reconnected", T("autopilot.processLabel", "Minecraft* 26.2 - Multiplayer", 33348)), true, AutoPilotEventKind.Reconnected));
    }

    private static void FillStats(StatsStore store)
    {
        var rnd = new Random(7);
        var today = DateTime.Today;
        for (int d = 35; d >= 0; d--)
        {
            var day = today.AddDays(-d);
            int failures = day == new DateTime(2026, 10, 28) ? 47 : day == new DateTime(2026, 10, 26) ? 19 : rnd.Next(0, 4);
            for (int i = 0; i < failures; i++)
            {
                var name = TunnelNames[rnd.Next(TunnelNames.Length)];
                store.Add(new StatEvent(day.AddMinutes(rnd.Next(0, 1440)), AutoPilotEventKind.TunnelDown, name, null, $"Verbindung {name} antwortet nicht mehr"));
            }
            if (rnd.Next(0, 3) == 0)
                store.Add(new StatEvent(day.AddHours(rnd.Next(0, 24)), AutoPilotEventKind.Switched, TunnelNames[rnd.Next(11)], "Minecraft* 26.2", "gewechselt"));
            if (rnd.Next(0, 6) == 0)
                store.Add(new StatEvent(day.AddHours(rnd.Next(0, 24)), AutoPilotEventKind.Kicked, null, "Minecraft* 26.2", "gekickt"));
            foreach (var n in TunnelNames.Take(3))
                store.Add(new TrafficSample(day.AddHours(12), n, rnd.Next(50, 400) * 1024L * 1024, rnd.Next(5, 40) * 1024L * 1024));
        }
    }

    private static string Conf(int port) =>
        $"[Interface]\nPrivateKey = {Convert.ToBase64String(X25519.GeneratePrivateKey())}\nAddress = 10.2.0.2/32\nDNS = 10.2.0.1\n" +
        $"[Peer]\nPublicKey = {Convert.ToBase64String(X25519.PublicKey(X25519.GeneratePrivateKey()))}\nAllowedIPs = 0.0.0.0/0\nEndpoint = 127.0.0.1:{port}\n";

    private static Process StartHelper()
    {
        var psi = new ProcessStartInfo(Environment.ProcessPath!, "--sleep") { UseShellExecute = false, CreateNoWindow = true };
        return Process.Start(psi)!;
    }

    public void Dispose()
    {
        foreach (var t in Tunnels) t.Stop();
        foreach (var p in _helpers) { try { p.Kill(); } catch { } p.Dispose(); }
        try { Directory.Delete(_dir, true); } catch { }
    }

    private sealed class NoLookup : IProcessLookup
    {
        public int? GetPid(byte protocol, ushort localPort, bool v6, bool requireFresh) => null;
        public const int ChromePid = 5151;
        public string? GetExePath(int pid) => pid == ChromePid ? @"C:\Program Files\Google\Chrome\Application\chrome.exe" : null;
    }
}
