using System.Text.Json;

namespace RatioVPN.Core.Countries;

/// <summary>Ein Tipp: wofür welches Land nützlich ist – mit Begründung, Quelle und Prüfdatum.</summary>
public sealed record CountryTip(
    string Id, string Category, string Title, IReadOnlyList<string> Countries, string Why, string? Caution,
    IReadOnlyList<string> Sources, DateOnly Checked);

/// <summary>Länder-Tipps aus der eingebetteten <c>tips.json</c> (liegt in der App, wird nicht nachgeladen).</summary>
public static class CountryTips
{
    /// <summary>Kategorien in Anzeigereihenfolge.</summary>
    public static IReadOnlyList<string> Categories { get; } =
        new[] { "Reisen", "Einkaufen & Abos", "Streaming & Medien", "Freiheit & Zensur", "Sicherheit unterwegs" };

    private static readonly Lazy<IReadOnlyList<CountryTip>> Loaded = new(Load);

    public static IReadOnlyList<CountryTip> All => Loaded.Value;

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
    }

    private static IReadOnlyList<CountryTip> Load()
    {
        using var stream = typeof(CountryTips).Assembly.GetManifestResourceStream("RatioVPN.Core.Countries.tips.json");
        if (stream == null) return Array.Empty<CountryTip>();
        var raw = JsonSerializer.Deserialize<List<Raw>>(stream, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        }) ?? new();
        return raw
            .Select(r => new CountryTip(r.Id, r.Category, r.Title, r.Countries.Select(c => c.Trim()).ToList(), r.Why,
                string.IsNullOrWhiteSpace(r.Caution) ? null : r.Caution, r.Sources,
                DateOnly.TryParse(r.Checked, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : default))
            .OrderBy(t => Categories.ToList().IndexOf(t.Category) is var i && i < 0 ? int.MaxValue : i)
            .ToList();
    }
}
