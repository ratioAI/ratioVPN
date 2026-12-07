using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace RatioVPN.Core.L10n;

/// <summary>
/// Texte der Oberfläche und der Meldungen in Deutsch und Englisch (eingebettete JSON-Dateien, flach: Schlüssel → Text).
/// Die Sprache wird einmal beim Start gesetzt; ein Wechsel in den Einstellungen wirkt nach dem Neustart.
/// </summary>
public static class L
{
    public const string German = "de";
    public const string English = "en";
    public static readonly IReadOnlyList<string> Languages = new[] { German, English };

    private static readonly Lazy<Dictionary<string, IReadOnlyDictionary<string, string>>> Tables = new(() =>
        Languages.ToDictionary(l => l, Load));

    private static volatile string _language = German;

    /// <summary>Aktive Sprache ("de" oder "en"). Unbekannte Werte fallen auf Englisch.</summary>
    public static string Language
    {
        get => _language;
        set => _language = value == German ? German : English;
    }

    /// <summary>
    /// Wählt die Sprache: ausdrückliche Einstellung ("de"/"en") gewinnt, sonst die Windows-Sprache
    /// (Deutsch bei de-*, alles andere Englisch).
    /// </summary>
    public static string Pick(string? setting, string? systemCulture)
    {
        if (setting == German || setting == English) return setting;
        return systemCulture != null && systemCulture.StartsWith("de", StringComparison.OrdinalIgnoreCase) ? German : English;
    }

    public static IReadOnlyDictionary<string, string> Table(string language) => Tables.Value[language];

    public static string T(string key) =>
        Table(_language).TryGetValue(key, out var text) ? text
        : Table(German).TryGetValue(key, out var fallback) ? fallback
        : key;

    public static string T(string key, params object?[] args)
    {
        var format = T(key);
        try { return string.Format(CultureInfo.CurrentCulture, format, args); }
        catch (FormatException) { return format; }
    }

    private static IReadOnlyDictionary<string, string> Load(string language)
    {
        using var stream = typeof(L).GetTypeInfo().Assembly.GetManifestResourceStream($"RatioVPN.Texts.{language}")
                           ?? throw new InvalidOperationException($"Texte für '{language}' fehlen.");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? new Dictionary<string, string>();
    }
}
