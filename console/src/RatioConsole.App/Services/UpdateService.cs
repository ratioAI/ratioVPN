using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using RatioConsole.Core.Diagnostics;
using RatioConsole.Core.Settings;
using RatioConsole.Core.Updates;

namespace RatioConsole.App.Services;

/// <summary>
/// Updates über die GitHub-Releases der Konsole. Geladen wird nur auf Wunsch und nur mit gültiger Signatur;
/// einspielen kann erst der Wächter beim nächsten Start, weil die laufende Konsole ihre Dateien sperrt.
/// Ohne Netz oder bei Ratenlimit bleibt der Zustand still „Unbekannt“; der Grund steht im Protokoll.
/// </summary>
public sealed class UpdateService : IUpdateService
{
    private const string UnsignedProblem = "Update ist nicht signiert";
    private const string BrokenProblem = "Update ist fehlerhaft";
    private const string DownloadProblem = "Download fehlgeschlagen";
    private const string DamagedProblem = "Download ist beschädigt";

    private const int MaxFeedBytes = 2 * 1024 * 1024;
    private const int MaxManifestBytes = 64 * 1024;
    private const long MaxPackageBytes = 512L * 1024 * 1024;
    private const int MaxRedirects = 5;
    private const int BufferBytes = 128 * 1024;
    private const int FullPercent = 100;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan DownloadIdleTimeout = TimeSpan.FromSeconds(60);

    private readonly AppPaths _paths;
    private readonly SystemSettings _settings;
    private readonly FileLog _log;
    private readonly UpdateVerifier _verifier = new();
    private readonly HttpClient _http;
    private Offer? _offer;

    public UpdateService(AppPaths paths, SystemSettings settings, FileLog log)
    {
        _paths = paths;
        _settings = settings;
        _log = log;
        CurrentVersion = ConsoleVersion.Of(typeof(UpdateService).Assembly);
        _http = CreateClient(CurrentVersion);
        if (StagedUpdate.TryGetPending(paths.UpdatesDirectory, CurrentVersion) is not { } staged) return;
        State = UpdateState.ReadyAfterRestart;
        AvailableVersion = staged.Manifest.Version;
    }

    public UpdateState State { get; private set; }
    public ConsoleVersion CurrentVersion { get; }
    public ConsoleVersion? AvailableVersion { get; private set; }
    public bool CanInstall => _offer is not null;
    public string? Problem { get; private set; }
    public int DownloadPercent { get; private set; }

    public event Action? Changed;

    public async Task CheckAsync()
    {
        if (State is UpdateState.Checking or UpdateState.Downloading or UpdateState.ReadyAfterRestart) return;
        Set(UpdateState.Checking);
        var result = await Task.Run(CheckOnlineAsync);
        _offer = result.Offer;
        AvailableVersion = result.Version;
        Problem = result.Problem;
        Set(result.State);
    }

    public async Task DownloadAsync()
    {
        if (_offer is not { } offer || State is UpdateState.Checking or UpdateState.Downloading) return;
        Problem = null;
        DownloadPercent = 0;
        Set(UpdateState.Downloading);
        var progress = new Progress<int>(percent =>
        {
            DownloadPercent = percent;
            Changed?.Invoke();
        });
        var problem = await Task.Run(() => DownloadAndStageAsync(offer, progress));
        Problem = problem;
        if (problem is null) _offer = null;
        Set(problem is null ? UpdateState.ReadyAfterRestart : UpdateState.Failed);
    }

    private void Set(UpdateState state)
    {
        State = state;
        Changed?.Invoke();
    }

    private async Task<CheckResult> CheckOnlineAsync()
    {
        var api = ReleaseFeed.ReleasesUri(_settings.UpdateRepository);
        if (api is null) return Quiet($"Update-Repo „{_settings.UpdateRepository}“ hat nicht die Form Besitzer/Repo");
        try
        {
            var feed = await GetFeedAsync(api);
            var release = ReleaseFeed.FindNewer(feed, _settings.UpdateTagPrefix, CurrentVersion);
            if (release is null) return new CheckResult(UpdateState.UpToDate);
            var staged = StagedUpdate.TryGetPending(_paths.UpdatesDirectory, CurrentVersion);
            if (staged?.Manifest.Version == release.Version) return new CheckResult(UpdateState.ReadyAfterRestart, release.Version);
            return await EvaluateAsync(release);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or FormatException)
        {
            return Quiet($"Update-Prüfung nicht möglich: {ex.Message}");
        }
    }

    /// <summary>Erst die Signatur über die exakten Bytes, dann der Inhalt; ohne gültige Signatur wird nichts geladen.</summary>
    private async Task<CheckResult> EvaluateAsync(ConsoleRelease release)
    {
        var manifestUrl = release.AssetUrl(ReleaseFeed.ManifestAssetName);
        var signatureUrl = release.AssetUrl(ReleaseFeed.SignatureAssetName);
        if (manifestUrl is null || signatureUrl is null) return Offered(release, UnsignedProblem);
        if (!UpdateVerifier.IsAllowedDownload(manifestUrl) || !UpdateVerifier.IsAllowedDownload(signatureUrl))
            return Offered(release, BrokenProblem);

        var manifestBytes = await GetSmallAsync(new Uri(manifestUrl));
        var signature = Encoding.ASCII.GetString(await GetSmallAsync(new Uri(signatureUrl)));
        if (!_verifier.IsSignatureValid(manifestBytes, signature)) return Offered(release, UnsignedProblem);

        ConsoleUpdateManifest manifest;
        try
        {
            manifest = ConsoleUpdateManifest.Parse(manifestBytes);
        }
        catch (FormatException ex)
        {
            _log.Write($"Update {release.Version}: {ex.Message}");
            return Offered(release, BrokenProblem);
        }
        // Ein altes, echt signiertes Manifest darf nicht unter einem neueren Tag wieder auftauchen.
        if (manifest.Version != release.Version) return Offered(release, BrokenProblem);
        if (release.AssetUrl(manifest.Zip) is not { } packageUrl || !UpdateVerifier.IsAllowedDownload(packageUrl))
            return Offered(release, BrokenProblem);
        return new CheckResult(UpdateState.Available, release.Version, null, new Offer(manifest, manifestBytes, new Uri(packageUrl)));
    }

    private CheckResult Offered(ConsoleRelease release, string problem)
    {
        _log.Write($"Update {release.Version} gefunden, nicht installierbar: {problem}");
        return new CheckResult(UpdateState.Available, release.Version, problem);
    }

    private CheckResult Quiet(string reason)
    {
        _log.Write(reason);
        return new CheckResult(UpdateState.Unknown);
    }

    /// <returns>null bei Erfolg, sonst der Grund für die Anzeige.</returns>
    private async Task<string?> DownloadAndStageAsync(Offer offer, IProgress<int> progress)
    {
        var part = Path.Combine(_paths.UpdatesDirectory, $"{offer.Manifest.Version}.zip.part");
        try
        {
            Directory.CreateDirectory(_paths.UpdatesDirectory);
            await DownloadFileAsync(offer.PackageUri, part, progress);
            bool isIntact;
            using (var zip = File.OpenRead(part)) isIntact = UpdateVerifier.MatchesHash(zip, offer.Manifest.Sha256);
            if (!isIntact)
            {
                _log.Write($"Update {offer.Manifest.Version}: Paket passt nicht zur Prüfsumme");
                return DamagedProblem;
            }
            StagedUpdate.Stage(_paths.UpdatesDirectory, offer.ManifestBytes, part);
            _log.Write($"Update {offer.Manifest.Version} geladen, wird beim nächsten Start eingespielt");
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            _log.Write($"Update {offer.Manifest.Version} nicht geladen: {ex.Message}");
            return DownloadProblem;
        }
        finally
        {
            DeletePart(part);
        }
    }

    private void DeletePart(string part)
    {
        try
        {
            File.Delete(part);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Write($"Teil-Download nicht gelöscht: {ex.Message}");
        }
    }

    private async Task<byte[]> GetFeedAsync(Uri api)
    {
        using var timeout = new CancellationTokenSource(RequestTimeout);
        using var request = new HttpRequestMessage(HttpMethod.Get, api);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"GitHub antwortet mit {(int)response.StatusCode} (offline oder Ratenlimit)", null, response.StatusCode);
        return await ReadLimitedAsync(response, MaxFeedBytes, timeout.Token);
    }

    private async Task<byte[]> GetSmallAsync(Uri url)
    {
        using var timeout = new CancellationTokenSource(RequestTimeout);
        using var response = await GetAllowedAsync(url, timeout.Token);
        return await ReadLimitedAsync(response, MaxManifestBytes, timeout.Token);
    }

    private async Task DownloadFileAsync(Uri url, string path, IProgress<int> progress)
    {
        HttpResponseMessage response;
        using (var headers = new CancellationTokenSource(RequestTimeout))
        {
            response = await GetAllowedAsync(url, headers.Token);
        }
        using (response)
        {
            long? total = response.Content.Headers.ContentLength;
            if (total > MaxPackageBytes) throw new IOException("Das Paket ist zu groß.");
            await using var source = await response.Content.ReadAsStreamAsync();
            await using var target = File.Create(path);
            await CopyWithProgressAsync(source, target, total, progress);
        }
    }

    private static async Task CopyWithProgressAsync(Stream source, Stream target, long? total, IProgress<int> progress)
    {
        var buffer = new byte[BufferBytes];
        long done = 0;
        int reported = 0;
        using var idle = new CancellationTokenSource();
        while (true)
        {
            // Kommt eine Minute lang nichts an, gilt der Download als abgebrochen, statt ewig „lädt“ zu zeigen.
            idle.CancelAfter(DownloadIdleTimeout);
            int read = await source.ReadAsync(buffer, idle.Token);
            if (read == 0) return;
            done += read;
            if (done > MaxPackageBytes) throw new IOException("Das Paket ist zu groß.");
            await target.WriteAsync(buffer.AsMemory(0, read));
            int percent = total is > 0 ? (int)Math.Min(FullPercent, done * FullPercent / total.Value) : 0;
            if (percent == reported) continue;
            reported = percent;
            progress.Report(percent);
        }
    }

    /// <summary>GitHub leitet Release-Dateien auf einen Speicher-Host weiter; jedes Ziel muss erlaubt sein.</summary>
    private async Task<HttpResponseMessage> GetAllowedAsync(Uri url, CancellationToken token)
    {
        for (int hop = 0; hop <= MaxRedirects; hop++)
        {
            if (!UpdateVerifier.IsAllowedDownload(url)) throw new HttpRequestException($"Adresse {url.Host} ist für Updates nicht erlaubt.");
            var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
            if (response.IsSuccessStatusCode) return response;
            var status = response.StatusCode;
            var location = response.Headers.Location;
            response.Dispose();
            if (!IsRedirect(status) || location is null) throw new HttpRequestException($"Antwort {(int)status} für {url.Host}", null, status);
            url = location.IsAbsoluteUri ? location : new Uri(url, location);
        }
        throw new HttpRequestException("Zu viele Weiterleitungen.");
    }

    private static bool IsRedirect(HttpStatusCode status) => status is HttpStatusCode.MovedPermanently or HttpStatusCode.Found
        or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    private static async Task<byte[]> ReadLimitedAsync(HttpResponseMessage response, int maxBytes, CancellationToken token)
    {
        if (response.Content.Headers.ContentLength > maxBytes) throw new IOException("Die Antwort ist zu groß.");
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        using var buffer = new MemoryStream();
        var chunk = new byte[BufferBytes];
        int read;
        while ((read = await stream.ReadAsync(chunk, token)) > 0)
        {
            if (buffer.Length + read > maxBytes) throw new IOException("Die Antwort ist zu groß.");
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    /// <summary>Weiterleitungen folgt der Dienst selbst, damit jedes Ziel gegen die erlaubten Hosts geprüft wird.</summary>
    private static HttpClient CreateClient(ConsoleVersion version)
    {
        var client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("RatioConsole", version.ToString()));
        return client;
    }

    private sealed record Offer(ConsoleUpdateManifest Manifest, byte[] ManifestBytes, Uri PackageUri);

    private sealed record CheckResult(UpdateState State, ConsoleVersion? Version = null, string? Problem = null, Offer? Offer = null);
}
