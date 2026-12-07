using System.Text.Json;
using RatioVPN.Core.L10n;

namespace RatioVPN.Core.Countries;

/// <summary>Was ein Vorschlag bei einem Treffer tun würde (siehe Spec „Tipp-Vorschläge“).</summary>
public enum TipAction
{
    /// <summary>Ein anderes Land ausprobieren (Preise).</summary>
    Abroad,
    /// <summary>Dienst braucht ein bestimmtes Land.</summary>
    Country,
    /// <summary>Dienst im Heimatland nutzen.</summary>
    Home,
    /// <summary>Dienst besser ohne VPN.</summary>
    Direct,
}

/// <summary>Auslöser eines Tipps: Seitennamen (samt Unterdomains) und die Aktion.</summary>
public sealed record TipTrigger(IReadOnlyList<string> Domains, TipAction Action);

/// <summary>Ein Tipp: wofür welches Land nützlich ist – mit Begründung, Quelle und Prüfdatum.</summary>
public sealed record CountryTip(
    string Id, string Category, string Title, IReadOnlyList<string> Countries, string Why, string? Caution,
    IReadOnlyList<string> Sources, DateOnly Checked,
    string? TitleEn = null, string? WhyEn = null, string? CautionEn = null, TipTrigger? Trigger = null)
{
    private static bool English => L.Language != L.German;

    /// <summary>Titel in der aktiven Sprache (ohne Übersetzung: der deutsche).</summary>
    public string LocalTitle => English && !string.IsNullOrWhiteSpace(TitleEn) ? TitleEn : Title;
    public string LocalWhy => English && !string.IsNullOrWhiteSpace(WhyEn) ? WhyEn : Why;
    /// <summary>Warnhinweis in der aktiven Sprache; nur wenn der Tipp überhaupt einen hat.</summary>
    public string? LocalCaution => Caution == null ? null : English && !string.IsNullOrWhiteSpace(CautionEn) ? CautionEn : Caution;
}

/// <summary>Länder-Tipps aus der eingebetteten <c>tips.json</c> (liegt in der App, wird nicht nachgeladen).</summary>
public static class CountryTips
{
    /// <summary>Kategorien in Anzeigereihenfolge.</summary>
    public static IReadOnlyList<string> Categories { get; } =
        new[] { "Reisen", "Einkaufen & Abos", "Streaming & Medien", "Freiheit & Zensur", "Sicherheit unterwegs" };

    /// <summary>Überschrift einer Kategorie in der aktiven Sprache (die Kategorie selbst bleibt der deutsche Schlüssel aus tips.json).</summary>
    public static string CategoryLabel(string category) => category switch
    {
        "Reisen" => L.T("tips.cat.travel"),
        "Einkaufen & Abos" => L.T("tips.cat.shopping"),
        "Streaming & Medien" => L.T("tips.cat.streaming"),
        "Freiheit & Zensur" => L.T("tips.cat.freedom"),
        "Sicherheit unterwegs" => L.T("tips.cat.security"),
        _ => category,
    };

    private static readonly Lazy<IReadOnlyList<CountryTip>> Loaded = new(Load);

    public static IReadOnlyList<CountryTip> All => Loaded.Value;

    private static readonly Lazy<Dictionary<string, CountryTip>> ByDomain = new(() =>
    {
        var d = new Dictionary<string, CountryTip>(StringComparer.Ordinal);
        foreach (var t in All)
            if (t.Trigger != null)
                foreach (var name in t.Trigger.Domains) d.TryAdd(name, t);
        return d;
    });

    /// <summary>
    /// Tipp, dessen Auslöser diesen Namen trifft (der Name selbst oder eine Unterdomain eines Eintrags), samt dem
    /// getroffenen Eintrag. null = kein Treffer.
    /// </summary>
    public static (CountryTip Tip, string Domain)? Match(string name)
    {
        name = name.Trim().TrimEnd('.').ToLowerInvariant();
        var map = ByDomain.Value;
        while (name.Length > 0)
        {
            if (map.TryGetValue(name, out var tip)) return (tip, name);
            int dot = name.IndexOf('.');
            if (dot < 0) break;
            name = name[(dot + 1)..];
        }
        return null;
    }

    private sealed class Raw
    {
        public string Id { get; set; } = "";
        public string Category { get; set; } = "";
        public string Title { get; set; } = "";
        public List<string> Countries { get; set; } = new();
        public string Why { get; set; } = "";
        public string? Caution { get; set; }
        public List<string> Sources { get; set; } = new();
        public string Checked { get; set; } = "";
        public RawTrigger? Trigger { get; set; }
    }

    private sealed class RawTrigger
    {
        public List<string> Domains { get; set; } = new();
        public string Action { get; set; } = "";
    }

    private static TipTrigger? ToTrigger(RawTrigger? r)
    {
        if (r == null) return null;
        TipAction? action = r.Action.Trim().ToLowerInvariant() switch
        {
            "abroad" => TipAction.Abroad,
            "country" => TipAction.Country,
            "home" => TipAction.Home,
            "direct" => TipAction.Direct,
            _ => null,
        };
        var domains = r.Domains.Select(d => d.Trim().TrimEnd('.').ToLowerInvariant()).Where(d => d.Length > 0).Distinct().ToList();
        return action == null || domains.Count == 0 ? null : new TipTrigger(domains, action.Value);
    }

    private sealed class RawEn
    {
        public string? Title { get; set; }
        public string? Why { get; set; }
        public string? Caution { get; set; }
    }

    private static IReadOnlyList<CountryTip> Load()
    {
        using var stream = typeof(CountryTips).Assembly.GetManifestResourceStream("RatioVPN.Core.Countries.tips.json");
        if (stream == null) return Array.Empty<CountryTip>();
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };
        var raw = JsonSerializer.Deserialize<List<Raw>>(stream, options) ?? new();
        var en = new Dictionary<string, RawEn>();
        using (var enStream = typeof(CountryTips).Assembly.GetManifestResourceStream("RatioVPN.Core.Countries.tips-en.json"))
            if (enStream != null) en = JsonSerializer.Deserialize<Dictionary<string, RawEn>>(enStream, options) ?? en;
        return raw
            .Select(r => new CountryTip(r.Id, r.Category, r.Title, r.Countries.Select(c => c.Trim()).ToList(), r.Why,
                string.IsNullOrWhiteSpace(r.Caution) ? null : r.Caution, r.Sources,
                DateOnly.TryParse(r.Checked, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : default,
                en.GetValueOrDefault(r.Id)?.Title, en.GetValueOrDefault(r.Id)?.Why, en.GetValueOrDefault(r.Id)?.Caution,
                ToTrigger(r.Trigger)))
            .OrderBy(t => Categories.ToList().IndexOf(t.Category) is var i && i < 0 ? int.MaxValue : i)
            .ToList();
    }
}
