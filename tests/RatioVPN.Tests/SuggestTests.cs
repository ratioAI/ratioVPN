using RatioVPN.Core.Countries;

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
