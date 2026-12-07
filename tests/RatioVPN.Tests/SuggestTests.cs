using RatioVPN.Core.Countries;
using RatioVPN.Core;
using RatioVPN.Core.Settings;
using RatioVPN.Core.Routing;

/// <summary>Tests für „Länder-Tipps von selbst vorschlagen“ (Variante B).</summary>
static partial class SuggestTests
{
    public delegate void CheckFn(string name, bool ok, string? detail = null);

    public static void Triggers(CheckFn Check)
    {
        Console.WriteLine("Länder-Tipps: Auslöser:");
        var m = CountryTips.Match("lufthansa.com");
        Check("Name trifft den Tipp", m?.Tip.Id == "flug-verkaufsland" && m?.Domain == "lufthansa.com", m?.Tip.Id);
        m = CountryTips.Match("WWW.Lufthansa.COM.");
        Check("Unterdomain, Großschreibung und Punkt am Ende", m?.Tip.Id == "flug-verkaufsland" && m?.Domain == "lufthansa.com", m?.Tip.Id);
        Check("notlufthansa.com trifft nicht", CountryTips.Match("notlufthansa.com") == null);
        Check("lufthansa.com.evil.net trifft nicht", CountryTips.Match("lufthansa.com.evil.net") == null);
        m = CountryTips.Match("api.spotify.com");
        Check("api.spotify.com → Spotify-Tipp (Heimatland)", m?.Tip.Id == "spotify-wohnsitzland" && m?.Tip.Trigger?.Action == TipAction.Home, m?.Tip.Id);
        Check("Leerer Name trifft nicht", CountryTips.Match("") == null);

        var withTrigger = CountryTips.All.Where(t => t.Trigger != null).ToList();
        Check("Jeder Auslöser hat Namen", withTrigger.All(t => t.Trigger!.Domains.Count > 0 && t.Trigger.Domains.All(d => d.Length > 0 && d == d.ToLowerInvariant() && !d.EndsWith('.'))));
        var dup = withTrigger.SelectMany(t => t.Trigger!.Domains.Select(d => (d, t.Id))).GroupBy(x => x.d).FirstOrDefault(g => g.Count() > 1);
        Check("Kein Name in zwei Tipps", dup == null, dup?.Key);
        var expected = new Dictionary<string, TipAction>
        {
            ["flug-verkaufsland"] = TipAction.Abroad, ["hotel-preise-pruefen"] = TipAction.Abroad,
            ["steam-heimatregion"] = TipAction.Home, ["spotify-wohnsitzland"] = TipAction.Home,
            ["ard-zdf-mediathek"] = TipAction.Country, ["orf-on"] = TipAction.Country, ["play-srf"] = TipAction.Country,
            ["bbc-iplayer"] = TipAction.Country, ["netflix-ausnehmen"] = TipAction.Direct, ["banking-unterwegs"] = TipAction.Home,
        };
        var wrong = expected.Where(kv => CountryTips.All.FirstOrDefault(t => t.Id == kv.Key)?.Trigger?.Action != kv.Value).Select(kv => kv.Key).ToList();
        Check("Die zehn Tipps der Tabelle haben die richtige Aktion", wrong.Count == 0, string.Join(",", wrong));
        var extra = withTrigger.Where(t => !expected.ContainsKey(t.Id)).Select(t => t.Id).ToList();
        Check("Andere Tipps haben keinen Auslöser", extra.Count == 0, string.Join(",", extra));
        foreach (var (name, id) in new[] { ("www.ardmediathek.de", "ard-zdf-mediathek"), ("play.srf.ch", "play-srf"), ("www.bbc.co.uk", "bbc-iplayer"),
                     ("www.netflix.com", "netflix-ausnehmen"), ("www.paypal.com", "banking-unterwegs"), ("store.steampowered.com", "steam-heimatregion"),
                     ("www.booking.com", "hotel-preise-pruefen"), ("tvthek.orf.at", "orf-on") })
            Check($"{name} → {id}", CountryTips.Match(name)?.Tip.Id == id, CountryTips.Match(name)?.Tip.Id);
    }
}

static partial class SuggestTests
{
    public static void Settings(CheckFn Check)
    {
        Console.WriteLine("Tipp-Vorschläge: Einstellungen:");
        var dir = Path.Combine(Path.GetTempPath(), "ratiovpn-test-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "settings.json");
        var c = new VpnController(new SettingsStore(path), new PlainProtector(), new FakeLookup(), null);
        c.Start();
        Check("Standard: Vorschläge an, nichts weggeklickt", c.Settings.Suggestions.Enabled && c.Settings.Suggestions.DismissedTips.Count == 0);
        c.SetSuggestionsEnabled(false);
        c.DismissTip("orf-on");
        c.DismissTip("orf-on");
        Check("Weggeklickter Tipp nur einmal gemerkt", c.Settings.Suggestions.DismissedTips.Count == 1);
        var c2 = new VpnController(new SettingsStore(path), new PlainProtector(), new FakeLookup(), null);
        c2.Start();
        Check("Schalter und weggeklickte Tipps überstehen einen Neustart",
            !c2.Settings.Suggestions.Enabled && c2.Settings.Suggestions.DismissedTips.SequenceEqual(new[] { "orf-on" }));
        c2.Dispose();

        var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        node.Remove("Suggestions");
        node["AutoRules"] = null;
        File.WriteAllText(path, node.ToJsonString());
        var c3 = new VpnController(new SettingsStore(path), new PlainProtector(), new FakeLookup(), null);
        c3.Start();
        Check("Nach einem Start von 1.0 aus settings.v2.json wiederhergestellt",
            !c3.Settings.Suggestions.Enabled && c3.Settings.Suggestions.DismissedTips.Contains("orf-on"));
        c3.Dispose();

        c.ResetDismissedTips();
        Check("Weggeklickte Tipps wieder zeigen", c.Settings.Suggestions.DismissedTips.Count == 0);
        c.Dispose();

        node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        node["Suggestions"] = null;
        File.WriteAllText(path, node.ToJsonString());
        var c4 = new VpnController(new SettingsStore(path), new PlainProtector(), new FakeLookup(), null);
        c4.Start();
        Check("\"Suggestions\": null → Standard", c4.Settings.Suggestions != null && c4.Settings.Suggestions.Enabled);
        c4.Dispose();
        try { Directory.Delete(dir, true); } catch { }
    }
}

sealed class FakeDnsQueries : IDnsQuerySource
{
    public event Action<int, string>? Query;
    public void Send(int pid, string name) => Query?.Invoke(pid, name);
}

static partial class SuggestTests
{
    public static void Suggester(CheckFn Check)
    {
        Console.WriteLine("Tipp-Vorschläge: Entscheiden:");
        var dir = Path.Combine(Path.GetTempPath(), "ratiovpn-test-" + Guid.NewGuid().ToString("N"));
        var lookup = new FakeLookup();
        var c = new VpnController(new SettingsStore(Path.Combine(dir, "settings.json")), new PlainProtector(), lookup, null);
        c.Start();
        var now = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Local);
        var ap = new AutoPilot(c, () => now);
        var co1 = c.ImportConfig("CO-1.conf", DnsTests.DnsConf());
        var gb1 = c.ImportConfig("GB-1.conf", DnsTests.DnsConf());
        var de1 = c.ImportConfig("DE-1.conf", DnsTests.DnsConf());
        var xx1 = c.ImportConfig("XX-1.conf", DnsTests.DnsConf());
        ap.Countries.Confirm(co1.Id, "CO", now);
        ap.Countries.Confirm(gb1.Id, "GB", now);
        ap.Countries.Confirm(de1.Id, "DE", now);
        var src = new FakeDnsQueries();
        const int ownPid = 4242;
        var sug = new TipSuggester(c, ap, lookup, src, () => now, "DE", ownPid);
        const string chrome = @"C:\Chrome\chrome.exe", firefox = @"C:\Firefox\firefox.exe";
        lookup.Exe[500] = chrome;
        lookup.Exe[600] = firefox;

        IReadOnlyList<Suggestion> Ask(int pid, string name) { now = now.AddSeconds(6); src.Send(pid, name); return sug.Step(); }
        bool Silent(int pid, string name) { var n = Ask(pid, name); return n.Count == 0 && sug.Cards.All(x => x.ExePath != lookup.Exe.GetValueOrDefault(pid) || x.Domain != CountryTips.Match(name)?.Domain); }
        void Clear() { foreach (var id in sug.Cards.Select(x => x.TipId).ToList()) sug.Later(id); now = now.AddDays(1); }

        var n = Ask(600, "www.lufthansa.com");
        Check("Direkt: lufthansa.com → Kolumbien vorgeschlagen und gemeldet",
            n.Count == 1 && n[0].TipId == "flug-verkaufsland" && n[0].Country == "CO" && n[0].Action == TipAction.Abroad
            && n[0].ProgramName == "Firefox" && n[0].Domain == "lufthansa.com" && n[0].ExePath == firefox && sug.Cards.Count == 1,
            string.Join(",", n.Select(x => x.TipId + x.Country)));
        now = now.AddSeconds(10);
        n = Ask(600, "lufthansa.com");
        Check("Am selben Tag keine zweite Meldung, nur eine Karte", n.Count == 0 && sug.Cards.Count == 1);
        now = now.AddDays(1);
        n = Ask(600, "lufthansa.com");
        Check("Am nächsten Tag wieder eine Meldung", n.Count == 1);

        c.AssignProgram(chrome, "Chrome", co1.Id);
        Clear();
        n = Ask(500, "lufthansa.com");
        Check("Über Kolumbien: nächstes Land mit Server (DE)", n.Count == 1 && n[0].Country == "DE" && n[0].ProgramName == "Chrome", n.FirstOrDefault()?.Country);

        Clear();
        c.AssignProgram(chrome, "Chrome", null);
        n = Ask(500, "booking.com");
        Check("Hotels: DE ist schon das Ausgangsland, AT/CH ohne Server → nichts", n.Count == 0 && sug.Cards.Count == 0, n.FirstOrDefault()?.Country);

        n = Ask(500, "www.bbc.co.uk");
        Check("BBC direkt → GB", n.Count == 1 && n[0].Country == "GB" && n[0].Action == TipAction.Country);
        Clear();
        c.AssignProgramCountry(chrome, "Chrome", "GB");
        Check("Länderwahl GB (noch blockiert, unbestätigt) → still", Silent(500, "bbc.co.uk"));
        c.AssignProgram(chrome, "Chrome", gb1.Id);
        Check("Fester Tunnel in GB → still", Silent(500, "bbc.co.uk"));

        c.AssignProgram(chrome, "Chrome", null);
        Check("Netflix direkt → still", Silent(500, "www.netflix.com"));
        c.AssignProgram(chrome, "Chrome", gb1.Id);
        n = Ask(500, "www.netflix.com");
        Check("Netflix über GB → ohne VPN", n.Count == 1 && n[0].Action == TipAction.Direct && n[0].Country == null);
        n = Ask(500, "open.spotify.com");
        Check("Spotify über GB → ohne VPN (Heimatland DE)", n.Count == 1 && n[0].TipId == "spotify-wohnsitzland" && n[0].Country == null);
        Clear();
        c.AssignProgram(chrome, "Chrome", de1.Id);
        Check("Spotify über DE → still", Silent(500, "spotify.com"));
        c.AssignProgram(chrome, "Chrome", null);
        Check("Spotify direkt → still", Silent(500, "spotify.com"));
        c.AssignProgram(chrome, "Chrome", RoutingEngine.BlockRule);
        Check("Blockiertes Programm → still", Silent(500, "bbc.co.uk"));
        c.AssignProgram(chrome, "Chrome", xx1.Id);
        Check("Tunnel ohne bestätigtes Land → still", Silent(500, "bbc.co.uk"));
        c.AssignProgram(chrome, "Chrome", null);

        // Ausschlüsse
        lookup.Exe[ownPid] = @"C:\RatioVPN\RatioVPN.exe";
        lookup.Exe[4] = @"C:\Windows\System32\ntoskrnl.exe";
        lookup.Exe[700] = @"C:\Windows\System32\svchost.exe";
        Check("Eigene App → still", Silent(ownPid, "bbc.co.uk"));
        Check("Systemprozess → still", Silent(4, "bbc.co.uk"));
        Check("svchost.exe → still", Silent(700, "bbc.co.uk"));
        Check("PID ohne .exe → still", Silent(800, "bbc.co.uk"));
        lookup.Exe[900] = chrome;
        c.Settings.WindowRules.Add(new WindowRuleEntry { Pid = 900, ExePath = chrome, TunnelId = gb1.Id });
        Check("Prozess mit Fenster-Regel → still", Silent(900, "bbc.co.uk"));
        c.Settings.WindowRules.Clear();
        Check("Unbekannter Name → still", Silent(500, "example.org"));

        // Nur eingeschaltete Server mit bestätigtem Land zählen
        Clear();
        c.SetTunnelEnabled(gb1.Id, false);
        Check("Ausgeschalteter Server im Land → kein Vorschlag (sonst bliebe das Programm blockiert)", Silent(600, "bbc.co.uk"));
        c.SetTunnelEnabled(gb1.Id, true);
        var gb2 = c.ImportConfig("GB-2.conf", DnsTests.DnsConf());
        c.SetTunnelEnabled(gb1.Id, false);
        c.Settings.Tunnels.First(t => t.Id == gb2.Id).DetectedCountry = "GB"; // gemerkt, in dieser Sitzung unbestätigt
        Check("Server mit nur gemerktem Land → kein Vorschlag", Silent(600, "bbc.co.uk"));
        c.SetTunnelEnabled(gb1.Id, true);
        c.RemoveTunnel(gb2.Id);

        // Grenzen
        Clear();
        src.Send(600, "www.bbc.co.uk");
        c.SetSuggestionsEnabled(false);
        Check("Hauptschalter aus: auch schon eingereihte Anfragen → still", sug.Step().Count == 0 && sug.Cards.Count == 0);
        c.SetSuggestionsEnabled(true);
        Ask(600, "bbc.co.uk");
        c.SetSuggestionsEnabled(false);
        sug.Step();
        Check("Hauptschalter aus: offene Karten verschwinden", sug.Cards.Count == 0);
        c.SetSuggestionsEnabled(false);
        Check("Hauptschalter aus → still", Silent(500, "bbc.co.uk"));
        c.SetSuggestionsEnabled(true);
        Clear();
        sug.Dismiss("bbc-iplayer");
        Check("Weggeklickt → gemerkt und still", c.Settings.Suggestions.DismissedTips.Contains("bbc-iplayer") && Silent(500, "bbc.co.uk"));
        sug.ResetDismissed();
        Check("Wieder zeigen → Vorschlag kommt", Ask(500, "bbc.co.uk").Count == 1);
        sug.Later("bbc-iplayer");
        Check("Später: Karte weg", sug.Cards.All(x => x.TipId != "bbc-iplayer"));
        Ask(500, "bbc.co.uk");
        Check("Später: weitere Treffer heute zeigen sie nicht", sug.Cards.All(x => x.TipId != "bbc-iplayer"));
        now = now.AddDays(1);
        Ask(500, "bbc.co.uk");
        Check("Später: am nächsten Tag wieder", sug.Cards.Any(x => x.TipId == "bbc-iplayer"));

        Clear();
        var at1 = c.ImportConfig("AT-1.conf", DnsTests.DnsConf());
        var ch1 = c.ImportConfig("CH-1.conf", DnsTests.DnsConf());
        ap.Countries.Confirm(at1.Id, "AT", now);
        ap.Countries.Confirm(ch1.Id, "CH", now);
        Check("ARD direkt (Heimatland DE) → still", Silent(600, "ardmediathek.de"));
        foreach (var name in new[] { "bbc.co.uk", "lufthansa.com", "on.orf.at", "play.srf.ch" }) Ask(600, name);
        Check("Höchstens 3 Karten, neueste zuerst",
            sug.Cards.Count == 3 && sug.Cards[0].TipId == "play-srf" && sug.Cards[2].TipId == "flug-verkaufsland",
            string.Join(",", sug.Cards.Select(x => x.TipId)));
        Ask(600, "lufthansa.com");
        Check("Gleicher Tipp ersetzt seine Karte", sug.Cards.Count(x => x.TipId == "flug-verkaufsland") == 1 && sug.Cards[0].TipId == "flug-verkaufsland");

        // Umsetzen
        int changed = 0;
        sug.CardsChanged += () => changed++;
        var card = sug.Cards.First(x => x.TipId == "flug-verkaufsland");
        sug.Apply(card);
        Check("Karte ist vor dem Umsetzen noch da", card.TipId == "flug-verkaufsland");
        Check("Umsetzen setzt die Länderwahl", c.CountryFor(firefox) == "CO" && sug.Cards.All(x => x.TipId != "flug-verkaufsland") && changed > 0);
        Check("Umsetzen steht im Verlauf", ap.History.Any(e => e.Message.Contains("Firefox") && e.Message.Contains("Kolumbien")), ap.History.FirstOrDefault()?.Message);
        Check("Danach heute kein Gegenvorschlag für dasselbe Programm", Silent(600, "paypal.com") && Silent(600, "bbc.co.uk"));
        Clear();
        c.AssignProgram(chrome, "Chrome", gb1.Id);
        var dn = Ask(500, "netflix.com");
        sug.Apply(dn[0]);
        Check("Umsetzen „ohne VPN“ entfernt die Regel", c.TunnelFor(chrome) == null);

        // Veraltete Karten
        Clear();
        c.AssignProgram(chrome, "Chrome", gb1.Id);
        Ask(500, "netflix.com");
        c.AssignProgram(chrome, "Chrome", null); // von Hand schon „ohne VPN“
        sug.Step();
        Check("Karte, die nichts mehr ändert, verschwindet", sug.Cards.All(x => x.TipId != "netflix-ausnehmen"));
        c.AssignProgram(chrome, "Chrome", gb1.Id);
        Ask(500, "netflix.com");
        var stale = sug.Cards.First(x => x.TipId == "netflix-ausnehmen");
        c.AssignProgram(chrome, "Chrome", null);
        sug.Apply(stale);
        Check("Veraltete Karte umsetzen ändert nichts", c.TunnelFor(chrome) == null && sug.Cards.Count == 0);
        Clear();
        c.AssignProgram(chrome, "Chrome", null);
        Ask(500, "lufthansa.com"); // direkt (DE) → CO
        c.AssignProgram(chrome, "Chrome", co1.Id);
        sug.Step();
        Check("Karte wird an die neue Lage angepasst (jetzt über CO → DE)", sug.Cards.FirstOrDefault()?.Country == "DE", sug.Cards.FirstOrDefault()?.Country);
        c.AssignProgram(chrome, "Chrome", null);

        // Last
        Clear();
        int p0 = sug.Processed;
        for (int i = 0; i < 600; i++) src.Send(1000 + i, $"host{i}.example.org");
        Check("Namen ohne Tipp werden gar nicht erst eingereiht", sug.Step().Count == 0 && sug.Processed == p0, $"{sug.Processed - p0}");
        for (int i = 0; i < 600; i++) src.Send(2000 + i, "bbc.co.uk");
        sug.Step();
        Check("600 Treffer auf einmal: höchstens 512 verarbeitet", sug.Processed - p0 == TipSuggester.MaxQueue, $"{sug.Processed - p0}");
        int before = sug.Processed;
        src.Send(600, "bbc.co.uk"); src.Send(600, "bbc.co.uk");
        sug.Step();
        Check("Gleiche Anfrage innerhalb von 5 s nur einmal geprüft", sug.Processed == before + 1, $"{sug.Processed - before}");
        c.Dispose();
        try { Directory.Delete(dir, true); } catch { }
    }
}

static partial class SuggestTests
{
    public static void Payload(CheckFn Check)
    {
        Console.WriteLine("Tipp-Vorschläge: DNS-Ereignis lesen:");
        var block = System.Text.Encoding.Unicode.GetBytes("lufthansa.com\0").Concat(new byte[8] { 1, 0, 0, 0, 0, 0, 0, 0 }).ToArray();
        Check("Name aus dem Ereignis (UTF-16 bis zur Null)", RatioVPN.Core.Dns.DnsEventPayload.ReadQueryName(block) == "lufthansa.com");
        Check("Leerer Block → null", RatioVPN.Core.Dns.DnsEventPayload.ReadQueryName(Array.Empty<byte>()) == null);
        Check("Nur Null → null", RatioVPN.Core.Dns.DnsEventPayload.ReadQueryName(new byte[] { 0, 0 }) == null);
        Check("Ohne Null → null", RatioVPN.Core.Dns.DnsEventPayload.ReadQueryName(System.Text.Encoding.Unicode.GetBytes("abc")) == null);
        Check("Ungerade Länge ohne Null → null", RatioVPN.Core.Dns.DnsEventPayload.ReadQueryName(new byte[] { 0x61, 0, 0x62 }) == null);
        var tooLong = System.Text.Encoding.Unicode.GetBytes(new string('a', 300) + "\0");
        Check("Über 255 Zeichen → null", RatioVPN.Core.Dns.DnsEventPayload.ReadQueryName(tooLong) == null);
        var sizes = RatioVPN.Core.Windows.DnsQueryWatcher.LayoutSizes;
        Check("ETW-Strukturen haben die Windows-Größen (x64)", !Environment.Is64BitProcess || sizes == (120, 448), sizes.ToString());
    }
}

static partial class SuggestTests
{
    public static void Texts(CheckFn Check)
    {
        Console.WriteLine("Tipp-Vorschläge: Texte:");
        var lang = RatioVPN.Core.L10n.L.Language;
        try
        {
            RatioVPN.Core.L10n.L.Language = "de";
            var tip = CountryTips.All.First(t => t.Id == "flug-verkaufsland");
            var s = new Suggestion(tip.Id, tip.LocalTitle, @"C:\Chrome\chrome.exe", "Chrome", "lufthansa.com", TipAction.Abroad, "CO", DateTime.Now);
            Check("Meldungstitel (DE)", TipSuggester.NotifyTitle(s) == "Tipp für lufthansa.com", TipSuggester.NotifyTitle(s));
            Check("Meldungstext (DE)", TipSuggester.NotifyText(s) == "Flüge über die Länderseite vergleichen – Chrome über 🇨🇴 Kolumbien?", TipSuggester.NotifyText(s));
            var d = s with { Action = TipAction.Direct, Country = null };
            Check("Meldungstext ohne VPN (DE)", TipSuggester.NotifyText(d) == "Flüge über die Länderseite vergleichen – Chrome ohne VPN?", TipSuggester.NotifyText(d));
            RatioVPN.Core.L10n.L.Language = "en";
            var se = s with { Title = tip.LocalTitle };
            Check("Meldungstitel (EN)", TipSuggester.NotifyTitle(se) == "Tip for lufthansa.com", TipSuggester.NotifyTitle(se));
            Check("Meldungstext (EN)", TipSuggester.NotifyText(se) == "Compare flights on the airline's country site – Chrome via 🇨🇴 Colombia?", TipSuggester.NotifyText(se));
            Check("Knopf ohne VPN (EN)", TipSuggester.ActionLabel(d) == "Chrome without VPN", TipSuggester.ActionLabel(d));
        }
        finally { RatioVPN.Core.L10n.L.Language = lang; }
    }
}
