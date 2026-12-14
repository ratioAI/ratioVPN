using System.Text.RegularExpressions;

namespace RatioConsole.Core.Library.Formats;

/// <summary>
/// Liest nur flache Zeilen „schlüssel: wert“ ohne Einrückung, wie sie Riot in product_settings.yaml schreibt.
/// Verschachteltes, Listen und Kommentare werden übersprungen; ein echter YAML-Parser wäre hier eine Abhängigkeit zu viel.
/// </summary>
public static partial class SimpleYaml
{
    public static IReadOnlyDictionary<string, string> Parse(string text)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in text.Split('\n'))
        {
            var match = FlatLine().Match(line.TrimEnd('\r'));
            if (!match.Success) continue;
            var value = ReadValue(match.Groups["value"].Value.Trim());
            if (value.Length > 0) values.TryAdd(match.Groups["key"].Value, value);
        }
        return values;
    }

    private static string ReadValue(string raw)
    {
        if (raw.Length >= 2 && raw[0] == '"' && raw[^1] == '"')
            return raw[1..^1].Replace("\\\"", "\"").Replace("\\\\", "\\");
        if (raw.Length >= 2 && raw[0] == '\'' && raw[^1] == '\'')
            return raw[1..^1].Replace("''", "'");
        int comment = raw.IndexOf(" #", StringComparison.Ordinal);
        return (comment < 0 ? raw : raw[..comment]).Trim();
    }

    [GeneratedRegex(@"^(?<key>[A-Za-z0-9_.\-]+):(?:\s+(?<value>.*))?$")]
    private static partial Regex FlatLine();
}
