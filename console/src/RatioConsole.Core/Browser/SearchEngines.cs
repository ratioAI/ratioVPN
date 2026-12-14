namespace RatioConsole.Core.Browser;

/// <param name="Id">Wert in den Einstellungen (Browser.SearchEngine).</param>
/// <param name="QueryPrefix">Adresse, an die der kodierte Suchbegriff angehängt wird.</param>
public sealed record SearchEngine(string Id, string Name, string QueryPrefix);

/// <summary>Wählbare Suchmaschinen; DuckDuckGo ist Standard und gilt auch für unbekannte Werte.</summary>
public static class SearchEngines
{
    public const string DefaultId = "duckduckgo";

    public static IReadOnlyList<SearchEngine> All { get; } =
    [
        new(DefaultId, "DuckDuckGo", "https://duckduckgo.com/?q="),
        new("google", "Google", "https://www.google.com/search?q="),
        new("startpage", "Startpage", "https://www.startpage.com/do/search?q="),
        new("ecosia", "Ecosia", "https://www.ecosia.org/search?q="),
        new("bing", "Bing", "https://www.bing.com/search?q="),
    ];

    public static SearchEngine ById(string? id) =>
        All.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase)) ?? All[0];

    /// <summary>Umlaute und Sonderzeichen werden als UTF-8 prozentkodiert.</summary>
    public static string SearchUrl(string? engineId, string term) => ById(engineId).QueryPrefix + Uri.EscapeDataString(term.Trim());
}
