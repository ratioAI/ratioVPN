using RatioVPN.Core.Countries;
using RatioVPN.Core;
using RatioVPN.Core.Settings;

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
