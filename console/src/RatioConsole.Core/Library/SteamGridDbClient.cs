using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using RatioConsole.Core.Settings;

namespace RatioConsole.Core.Library;

/// <summary>Ein heruntergeladenes Cover samt Dateiendung, die zum geprüften Bildformat passt.</summary>
public sealed record CoverImage(byte[] Data, string Extension);

/// <summary>
/// Sucht Cover bei SteamGridDB. Gibt null zurück, wenn es sicher kein brauchbares Bild gibt; Netzfehler werfen
/// HttpRequestException, damit der Aufrufer sie von „nichts gefunden“ unterscheiden kann.
/// </summary>
public sealed class SteamGridDbClient : IDisposable
{
    public const int MaxImageBytes = 8 * 1024 * 1024;
    private const int MaxJsonBytes = 1024 * 1024;
    private const int CopyBufferBytes = 81920;
    private const string TrustedDomain = "steamgriddb.com";
    private static readonly Uri ApiBase = new("https://www.steamgriddb.com/api/v2/");
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(20);
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] JpegSignature = [0xFF, 0xD8, 0xFF];

    private static readonly Dictionary<string, string> ExtensionByMediaType = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image/png"] = ".png",
        ["image/jpeg"] = ".jpg",
        ["image/webp"] = ".webp",
    };

    private readonly HttpClient _http;
    private readonly ConsoleSecrets _secrets;

    public SteamGridDbClient(HttpMessageHandler handler, ConsoleSecrets secrets)
    {
        _http = new HttpClient(handler, disposeHandler: false) { Timeout = RequestTimeout };
        _secrets = secrets;
    }

    /// <summary>Der Schlüssel wird bei jedem Aufruf gelesen, weil er in den Einstellungen nachgetragen werden kann.</summary>
    public bool HasKey => !string.IsNullOrWhiteSpace(_secrets.SteamGridDbKey);

    public void Dispose() => _http.Dispose();

    public async Task<CoverImage?> FindCoverAsync(string title, CancellationToken cancellationToken)
    {
        var key = _secrets.SteamGridDbKey?.Trim();
        if (string.IsNullOrEmpty(key)) return null;

        using var search = await GetJsonAsync($"search/autocomplete/{Uri.EscapeDataString(title)}", key, cancellationToken);
        if (FirstResult(search, "id") is not { ValueKind: JsonValueKind.Number } id || !id.TryGetInt64(out var gameId)) return null;
        return await FindGridAsync($"grids/game/{gameId}", key, cancellationToken);
    }

    /// <summary>Cover zu einer Steam-App-ID; anders als die Titelsuche trifft das immer die richtige Ausgabe des Spiels.</summary>
    public async Task<CoverImage?> FindCoverForSteamAppAsync(string appId, CancellationToken cancellationToken)
    {
        var key = _secrets.SteamGridDbKey?.Trim();
        if (string.IsNullOrEmpty(key)) return null;
        return await FindGridAsync($"grids/steam/{Uri.EscapeDataString(appId)}", key, cancellationToken);
    }

    private async Task<CoverImage?> FindGridAsync(string gridsPath, string key, CancellationToken cancellationToken)
    {
        using var grids = await GetJsonAsync($"{gridsPath}?dimensions=600x900&types=static", key, cancellationToken);
        if (FirstResult(grids, "url") is not { ValueKind: JsonValueKind.String } url) return null;
        if (!Uri.TryCreate(url.GetString(), UriKind.Absolute, out var imageUrl) || !IsTrustedImageUrl(imageUrl)) return null;

        return await DownloadImageAsync(imageUrl, cancellationToken);
    }

    /// <summary>Nur HTTPS von SteamGridDB selbst; der Schlüssel geht ausschließlich an die API, nie an den Bildserver.</summary>
    private static bool IsTrustedImageUrl(Uri url) =>
        url.Scheme == Uri.UriSchemeHttps &&
        (url.Host.Equals(TrustedDomain, StringComparison.OrdinalIgnoreCase) ||
         url.Host.EndsWith("." + TrustedDomain, StringComparison.OrdinalIgnoreCase));

    private async Task<JsonDocument?> GetJsonAsync(string path, string key, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(ApiBase, path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        var body = await ReadLimitedAsync(response.Content, MaxJsonBytes, cancellationToken)
            ?? throw new HttpRequestException("SteamGridDB-Antwort ist zu groß.");
        return JsonDocument.Parse(body);
    }

    /// <summary>Erster Eintrag in „data“ einer erfolgreichen Antwort, sonst null.</summary>
    private static JsonElement? FirstResult(JsonDocument? document, string property)
    {
        if (document?.RootElement is not { ValueKind: JsonValueKind.Object } root) return null;
        if (!root.TryGetProperty("success", out var success) || success.ValueKind != JsonValueKind.True) return null;
        if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array || data.GetArrayLength() == 0) return null;
        var first = data[0];
        return first.ValueKind == JsonValueKind.Object && first.TryGetProperty(property, out var value) ? value : null;
    }

    private async Task<CoverImage?> DownloadImageAsync(Uri url, CancellationToken cancellationToken)
    {
        using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        // Nach einer Weiterleitung zählt die tatsächliche Adresse.
        if (response.RequestMessage?.RequestUri is { } finalUrl && !IsTrustedImageUrl(finalUrl)) return null;

        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (mediaType is null || !ExtensionByMediaType.TryGetValue(mediaType, out var extension)) return null;
        if (response.Content.Headers.ContentLength > MaxImageBytes) return null;

        var data = await ReadLimitedAsync(response.Content, MaxImageBytes, cancellationToken);
        return data is not null && HasSignature(data, extension) ? new CoverImage(data, extension) : null;
    }

    /// <summary>Liest höchstens maxBytes; null, wenn mehr kommt. Content-Length allein ist keine Garantie.</summary>
    private static async Task<byte[]?> ReadLimitedAsync(HttpContent content, int maxBytes, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[CopyBufferBytes];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > maxBytes) return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    /// <summary>Die Bilddaten müssen zum gemeldeten Format passen, bevor ein Decoder sie bekommt.</summary>
    private static bool HasSignature(byte[] data, string extension) => extension switch
    {
        ".png" => data.AsSpan().StartsWith(PngSignature),
        ".jpg" => data.AsSpan().StartsWith(JpegSignature),
        ".webp" => data.Length >= 12 && data.AsSpan(0, 4).SequenceEqual("RIFF"u8) && data.AsSpan(8, 4).SequenceEqual("WEBP"u8),
        _ => false,
    };
}
