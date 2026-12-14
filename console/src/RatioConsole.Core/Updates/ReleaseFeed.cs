using System.Text.Json;

namespace RatioConsole.Core.Updates;

/// <summary>Ein Release der Konsole auf GitHub mit seinen Dateien (Name → Download-Adresse).</summary>
public sealed record ConsoleRelease(ConsoleVersion Version, string Tag, IReadOnlyDictionary<string, string> Assets)
{
    public string? AssetUrl(string name) => Assets.TryGetValue(name, out var url) ? url : null;
}

/// <summary>
/// Liest die Release-Liste von GitHub. Konsole und Ratio VPN teilen sich ein Repo; die Konsole erkennt ihre Releases
/// am Tag-Präfix, weil sie nicht als „latest“ markiert werden dürfen (sonst fände das Update von Ratio VPN nichts mehr).
/// </summary>
public static class ReleaseFeed
{
    public const string DefaultTagPrefix = "console-v";
    public const string ManifestAssetName = "console-latest.json";
    public const string SignatureAssetName = "console-latest.json.sig";
    public const int PageSize = 30;

    private const int MaxNamePartLength = 100;

    /// <summary>Adresse der Release-Liste; null, wenn die Einstellung nicht die Form „Besitzer/Repo“ hat.</summary>
    public static Uri? ReleasesUri(string? repository)
    {
        var parts = (repository ?? "").Split('/');
        if (parts.Length != 2 || !parts.All(IsSafeNamePart)) return null;
        return new Uri($"https://api.github.com/repos/{parts[0]}/{parts[1]}/releases?per_page={PageSize}");
    }

    /// <summary>
    /// Neuestes veröffentlichtes Release mit passendem Tag, das neuer ist als <paramref name="current"/>; null, wenn es
    /// keines gibt. Entwürfe und Vorabversionen zählen nicht.
    /// </summary>
    /// <exception cref="FormatException">Die Antwort ist keine Release-Liste.</exception>
    public static ConsoleRelease? FindNewer(ReadOnlyMemory<byte> utf8Json, string? tagPrefix, ConsoleVersion current)
    {
        var prefix = string.IsNullOrWhiteSpace(tagPrefix) ? DefaultTagPrefix : tagPrefix.Trim();
        using var document = ParseList(utf8Json);
        ConsoleRelease? newest = null;
        foreach (var item in document.RootElement.EnumerateArray())
        {
            var release = ReadRelease(item, prefix);
            if (release is null || release.Version <= current) continue;
            if (newest is null || release.Version > newest.Version) newest = release;
        }
        return newest;
    }

    private static JsonDocument ParseList(ReadOnlyMemory<byte> utf8Json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(utf8Json);
        }
        catch (JsonException ex)
        {
            throw new FormatException("Die Release-Liste ist kein gültiges JSON.", ex);
        }
        if (document.RootElement.ValueKind == JsonValueKind.Array) return document;
        document.Dispose();
        throw new FormatException("Die Release-Liste ist keine Liste.");
    }

    private static ConsoleRelease? ReadRelease(JsonElement item, string prefix)
    {
        if (item.ValueKind != JsonValueKind.Object) return null;
        if (IsTrue(item, "draft") || IsTrue(item, "prerelease")) return null;
        if (Text(item, "tag_name") is not { } tag || !tag.StartsWith(prefix, StringComparison.Ordinal)) return null;
        if (!ConsoleVersion.TryParse(tag[prefix.Length..], out var version) || version.IsPrerelease) return null;
        return new ConsoleRelease(version, tag, ReadAssets(item));
    }

    private static Dictionary<string, string> ReadAssets(JsonElement release)
    {
        var assets = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!release.TryGetProperty("assets", out var list) || list.ValueKind != JsonValueKind.Array) return assets;
        foreach (var asset in list.EnumerateArray())
        {
            if (asset.ValueKind != JsonValueKind.Object) continue;
            if (Text(asset, "name") is { } name && Text(asset, "browser_download_url") is { } url) assets[name] = url;
        }
        return assets;
    }

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool IsTrue(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.True;

    private static bool IsSafeNamePart(string part) =>
        part.Length is > 0 and <= MaxNamePartLength && part != "." && part != ".."
        && part.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
}
