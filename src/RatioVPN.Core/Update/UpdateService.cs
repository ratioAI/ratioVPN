using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RatioVPN.Core.Update;

public sealed record TransportResponse(int Status, byte[] Body);

/// <summary>Netzzugriff der Update-Prüfung (in Tests ersetzt). Netzfehler werden als Ausnahme gemeldet.</summary>
public interface IUpdateTransport
{
    /// <summary>Kleine Antwort vollständig laden (höchstens maxBytes).</summary>
    Task<TransportResponse> GetAsync(string url, int maxBytes, CancellationToken ct);
    /// <summary>Datei laden. Gibt den HTTP-Status zurück.</summary>
    Task<int> DownloadAsync(string url, string targetPath, long maxBytes, IProgress<double>? progress, CancellationToken ct);
}

public enum UpdateStatus
{
    /// <summary>Kein neueres Release.</summary>
    UpToDate,
    /// <summary>Neuere Version, geprüft, kann geladen werden.</summary>
    Available,
    /// <summary>Neuere Version, aber diese Version ist zu alt für das automatische Update – von Hand laden.</summary>
    NeedsManual,
    /// <summary>Prüfung gerade nicht möglich (offline, Ratenlimit, nicht eingerichtet). Still behandeln.</summary>
    Unavailable,
    /// <summary>Etwas stimmt nicht (Signatur, Hash, Adresse). Dem Nutzer melden, nichts installieren.</summary>
    Rejected,
}

public enum UpdateProblem
{
    None, NotConfigured, Offline, RateLimited, NoRelease, ServerError,
    BadResponse, MissingFiles, ForeignUrl, BadSignature, BadManifest, VersionMismatch, BadHash, BadInstallerSignature, DownloadFailed,
}

public sealed record UpdateOffer(UpdateManifest Manifest, string InstallerUrl, string PageUrl);

public sealed record UpdateCheck(UpdateStatus Status, UpdateProblem Problem = UpdateProblem.None, UpdateOffer? Offer = null)
{
    public static UpdateCheck Unavailable(UpdateProblem p) => new(UpdateStatus.Unavailable, p);
    public static UpdateCheck Rejected(UpdateProblem p) => new(UpdateStatus.Rejected, p);
}

public sealed record UpdateDownload(string? InstallerPath, UpdateProblem Problem = UpdateProblem.None)
{
    public bool Ok => InstallerPath != null;
}

/// <summary>
/// Update über GitHub Releases: neuestes Release lesen, latest.json samt Signatur prüfen, Installer laden und prüfen.
/// Lädt nichts ohne ausdrücklichen Aufruf von <see cref="DownloadAsync"/> und startet nie selbst etwas.
/// </summary>
public sealed class UpdateService
{
    private const int MaxApiBytes = 2 * 1024 * 1024;
    private const int MaxManifestBytes = 64 * 1024;
    private const long MaxInstallerBytes = 400L * 1024 * 1024;

    private readonly IUpdateTransport _http;
    private readonly string _publicKey;
    private readonly string _apiReleases;
    private readonly string _downloadPrefix;

    public SemVer Current { get; }

    public UpdateService(IUpdateTransport transport, SemVer current, string? publicKey = null,
        string apiReleases = ProjectLinks.ApiReleases, string downloadPrefix = ProjectLinks.DownloadPrefix)
    {
        _http = transport;
        Current = current;
        _publicKey = publicKey ?? UpdateKey.PublicKey;
        _apiReleases = apiReleases;
        _downloadPrefix = downloadPrefix;
    }

    public bool Configured => !string.IsNullOrWhiteSpace(_publicKey);

    private sealed record Release(SemVer Version, string PageUrl, Dictionary<string, string> Assets);

    public async Task<UpdateCheck> CheckAsync(bool includeBeta, CancellationToken ct = default)
    {
        if (!Configured) return UpdateCheck.Unavailable(UpdateProblem.NotConfigured);
        try
        {
            var api = await _http.GetAsync(includeBeta ? _apiReleases + "?per_page=20" : _apiReleases + "/latest", MaxApiBytes, ct).ConfigureAwait(false);
            if (api.Status is 403 or 429) return UpdateCheck.Unavailable(UpdateProblem.RateLimited);
            if (api.Status == 404) return UpdateCheck.Unavailable(UpdateProblem.NoRelease);
            if (api.Status != 200) return UpdateCheck.Unavailable(UpdateProblem.ServerError);

            Release? release;
            try { release = Newest(api.Body, includeBeta); }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException)
            {
                return UpdateCheck.Unavailable(UpdateProblem.BadResponse);
            }
            if (release == null) return UpdateCheck.Unavailable(UpdateProblem.NoRelease);
            if (release.Version <= Current) return new UpdateCheck(UpdateStatus.UpToDate);

            if (!release.Assets.TryGetValue(UpdateManifest.FileName, out var manifestUrl)
                || !release.Assets.TryGetValue(UpdateManifest.SignatureFileName, out var sigUrl))
                return UpdateCheck.Rejected(UpdateProblem.MissingFiles);
            if (!IsOurs(manifestUrl) || !IsOurs(sigUrl)) return UpdateCheck.Rejected(UpdateProblem.ForeignUrl);

            var manifestBytes = await _http.GetAsync(manifestUrl, MaxManifestBytes, ct).ConfigureAwait(false);
            var sig = await _http.GetAsync(sigUrl, MaxManifestBytes, ct).ConfigureAwait(false);
            if (manifestBytes.Status != 200 || sig.Status != 200) return UpdateCheck.Unavailable(UpdateProblem.ServerError);

            // Erst die Signatur über die exakten Bytes, dann erst den Inhalt ansehen
            if (!UpdateSigner.Verify(manifestBytes.Body, Encoding.ASCII.GetString(sig.Body), _publicKey))
                return UpdateCheck.Rejected(UpdateProblem.BadSignature);

            UpdateManifest manifest;
            try { manifest = UpdateManifest.Parse(manifestBytes.Body); }
            catch (FormatException) { return UpdateCheck.Rejected(UpdateProblem.BadManifest); }

            // Ein altes, echt signiertes latest.json darf nicht unter einem neuen Tag wiederverwendet werden
            if (manifest.Version != release.Version) return UpdateCheck.Rejected(UpdateProblem.VersionMismatch);
            if (!release.Assets.TryGetValue(manifest.Installer, out var installerUrl)) return UpdateCheck.Rejected(UpdateProblem.MissingFiles);
            if (!IsOurs(installerUrl)) return UpdateCheck.Rejected(UpdateProblem.ForeignUrl);

            var offer = new UpdateOffer(manifest, installerUrl, release.PageUrl);
            return new UpdateCheck(Current < manifest.MinVersion ? UpdateStatus.NeedsManual : UpdateStatus.Available, UpdateProblem.None, offer);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or WebException)
        {
            return UpdateCheck.Unavailable(UpdateProblem.Offline);
        }
    }

    /// <summary>
    /// Lädt den Installer in <paramref name="directory"/> und prüft SHA-256 sowie die Authenticode-Regel.
    /// Bei jedem Fehler wird die geladene Datei gelöscht.
    /// </summary>
    public async Task<UpdateDownload> DownloadAsync(UpdateOffer offer, string directory, Func<string, SignerInfo> inspect,
        SignerInfo running, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (!IsOurs(offer.InstallerUrl) || !UpdateManifest.IsSafeFileName(offer.Manifest.Installer))
            return new UpdateDownload(null, UpdateProblem.ForeignUrl);
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, offer.Manifest.Installer);
        var part = path + ".part";
        try
        {
            int status;
            try { status = await _http.DownloadAsync(offer.InstallerUrl, part, MaxInstallerBytes, progress, ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is HttpRequestException or IOException or WebException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
            {
                return new UpdateDownload(null, UpdateProblem.DownloadFailed);
            }
            if (status != 200 || !File.Exists(part)) return new UpdateDownload(null, UpdateProblem.DownloadFailed);

            string hash;
            await using (var fs = File.OpenRead(part))
                hash = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false)).ToLowerInvariant();
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(hash), Encoding.ASCII.GetBytes(offer.Manifest.Sha256)))
                return new UpdateDownload(null, UpdateProblem.BadHash);

            File.Move(part, path, overwrite: true);
            SignerInfo installer;
            try { installer = inspect(path); }
            catch { installer = SignerInfo.Unsigned; }
            if (!SignaturePolicy.Accepts(running, installer))
            {
                TryDelete(path);
                return new UpdateDownload(null, UpdateProblem.BadInstallerSignature);
            }
            return new UpdateDownload(path);
        }
        finally
        {
            TryDelete(part);
        }
    }

    /// <summary>
    /// Öffnet den Installer so, dass ihn niemand mehr ändern, ersetzen oder löschen kann, und prüft den SHA-256 erneut.
    /// Der Aufrufer hält die Datei offen, bis der Installer gestartet ist. Liefert null, wenn die Datei fehlt oder nicht passt.
    /// </summary>
    public static FileStream? OpenVerified(string path, string sha256)
    {
        FileStream? fs = null;
        try
        {
            fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var hash = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
            if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(hash), Encoding.ASCII.GetBytes(sha256.ToLowerInvariant())))
                return fs;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        fs?.Dispose();
        return null;
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private bool IsOurs(string url) =>
        url.StartsWith(_downloadPrefix, StringComparison.Ordinal)
        && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https"
        && !url.Contains("..", StringComparison.Ordinal) && u.UserInfo.Length == 0;

    /// <summary>Neuestes veröffentlichtes Release aus der GitHub-Antwort (ein Objekt oder eine Liste).</summary>
    private static Release? Newest(byte[] json, bool includeBeta)
    {
        using var doc = JsonDocument.Parse(json);
        var items = doc.RootElement.ValueKind == JsonValueKind.Array
            ? doc.RootElement.EnumerateArray().ToList()
            : new List<JsonElement> { doc.RootElement };
        Release? best = null;
        foreach (var r in items)
        {
            if (r.ValueKind != JsonValueKind.Object) continue;
            if (r.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True) continue;
            if (!r.TryGetProperty("tag_name", out var tag) || !SemVer.TryParse(tag.GetString(), out var v)) continue;
            bool pre = v.IsPrerelease || (r.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True);
            if (pre && !includeBeta) continue;
            if (best != null && v <= best.Version) continue;
            var assets = new Dictionary<string, string>(StringComparer.Ordinal);
            if (r.TryGetProperty("assets", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var a in list.EnumerateArray())
                    if (a.TryGetProperty("name", out var n) && a.TryGetProperty("browser_download_url", out var u)
                        && n.GetString() is { } name && u.GetString() is { } url)
                        assets[name] = url;
            var page = r.TryGetProperty("html_url", out var h) && h.GetString() is { } hs && hs.StartsWith(ProjectLinks.RepoUrl, StringComparison.Ordinal)
                ? hs : ProjectLinks.ReleasesUrl;
            best = new Release(v, page, assets);
        }
        return best;
    }
}

/// <summary>Echter Netzzugriff über HttpClient.</summary>
public sealed class HttpUpdateTransport : IUpdateTransport, IDisposable
{
    private static readonly TimeSpan DownloadIdleTimeout = TimeSpan.FromSeconds(60);
    private readonly HttpClient _http;

    public HttpUpdateTransport(string userAgentVersion)
    {
        _http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };   // Fristen setzen GetAsync und DownloadAsync selbst
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("RatioVPN/" + userAgentVersion);
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json, application/octet-stream;q=0.9, */*;q=0.5");
    }

    public async Task<TransportResponse> GetAsync(string url, int maxBytes, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using var r = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        if (!r.IsSuccessStatusCode) return new TransportResponse((int)r.StatusCode, Array.Empty<byte>());
        await using var s = await r.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buf = new byte[16 * 1024];
        int n;
        while ((n = await s.ReadAsync(buf, timeout.Token).ConfigureAwait(false)) > 0)
        {
            if (ms.Length + n > maxBytes) throw new IOException("Antwort ist zu groß.");
            ms.Write(buf, 0, n);
        }
        return new TransportResponse(200, ms.ToArray());
    }

    public async Task<int> DownloadAsync(string url, string targetPath, long maxBytes, IProgress<double>? progress, CancellationToken ct)
    {
        HttpResponseMessage r;
        using (var connect = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            connect.CancelAfter(DownloadIdleTimeout);
            r = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, connect.Token).ConfigureAwait(false);
        }
        using var response = r;
        if (!r.IsSuccessStatusCode) return (int)r.StatusCode;
        long? total = r.Content.Headers.ContentLength;
        if (total > maxBytes) throw new IOException("Datei ist zu groß.");
        await using var s = await r.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var fs = File.Create(targetPath);
        var buf = new byte[128 * 1024];
        long done = 0;
        int n;
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
        while (true)
        {
            // Kommt länger nichts an, abbrechen – sonst bliebe „Update wird geladen“ für immer stehen
            idle.CancelAfter(DownloadIdleTimeout);
            n = await s.ReadAsync(buf, idle.Token).ConfigureAwait(false);
            if (n <= 0) break;
            done += n;
            if (done > maxBytes) throw new IOException("Datei ist zu groß.");
            await fs.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
            if (total > 0) progress?.Report((double)done / total.Value);
        }
        return 200;
    }

    public void Dispose() => _http.Dispose();
}
