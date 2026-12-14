using System.Net;
using System.Net.Http.Headers;
using System.Text;
using RatioConsole.Core.Diagnostics;
using RatioConsole.Core.Library;
using RatioConsole.Core.Settings;

namespace RatioConsole.Tests.Library;

public sealed class CoverResolverTests : IDisposable
{
    private const string SteamCache = @"C:\Program Files (x86)\Steam\appcache\librarycache";
    private const string SearchUrl = "https://www.steamgriddb.com/api/v2/search/autocomplete/Rocket%20League%C2%AE";
    private const string GridsUrl = "https://www.steamgriddb.com/api/v2/grids/game/5247?dimensions=600x900&types=static";
    private const string ImageUrl = "https://cdn2.steamgriddb.com/grid/0c8ce55163055c4da50a81e0a273468c.png";

    private static readonly byte[] PngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D, 0x49, 0x48, 0x44, 0x52];
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 20, 0, 0, TimeSpan.Zero);

    private static readonly GameEntry Dota = new()
    {
        Id = "steam:570",
        Title = "Dota 2",
        Source = GameSource.Steam,
        Launch = LaunchTarget.ForUri("steam://rungameid/570"),
        SteamAppId = "570",
    };

    private static readonly GameEntry RocketLeague = new()
    {
        Id = "epic:sugar",
        Title = "Rocket League®",
        Source = GameSource.Epic,
        Launch = LaunchTarget.ForUri("about:blank"),
    };

    private readonly string _root = Path.Combine(Path.GetTempPath(), "ratioconsole-tests-" + Guid.NewGuid().ToString("N"));
    private readonly FakeFileSystem _files = new();
    private readonly FakeHttpHandler _http = new();
    private readonly FakeTime _time = new(Now);
    private readonly ConsoleSecrets _secrets = new() { SteamGridDbKey = "test-schluessel" };

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string CoversDirectory => Path.Combine(_root, "covers");

    [Fact]
    public void Cover_PrefersCustomThenSteamCache()
    {
        _files.AddFile(@"D:\Cover\dota.png").AddFile($@"{SteamCache}\570\library_600x900.jpg");
        var resolver = CreateResolver();

        Assert.Equal(@"D:\Cover\dota.png", resolver.FindLocal(Dota, new GameUserData { CustomCover = @"D:\Cover\dota.png" }));
        Assert.Equal($@"{SteamCache}\570\library_600x900.jpg", resolver.FindLocal(Dota, new GameUserData { CustomCover = @"D:\Cover\weg.png" }),
            ignoreCase: true);
        Assert.Equal(@"D:\Cover\dota.png", resolver.FindLocal(Dota with { CoverPath = @"D:\Cover\dota.png" }, new GameUserData()));
    }

    [Fact]
    public void Cover_SteamCacheLayouts()
    {
        var resolver = CreateResolver();
        _files.AddFile($@"{SteamCache}\570_library_600x900.jpg");
        Assert.Equal($@"{SteamCache}\570_library_600x900.jpg", resolver.FindLocal(Dota, new GameUserData()), ignoreCase: true);

        _files.AddFile($@"{SteamCache}\570\4d1c2e9f0b7a\library_600x900.png");
        Assert.Equal($@"{SteamCache}\570\4d1c2e9f0b7a\library_600x900.png", resolver.FindLocal(Dota, new GameUserData()), ignoreCase: true);

        Assert.Null(resolver.FindLocal(Dota with { SteamAppId = @"..\..\Windows" }, new GameUserData()));
    }

    [Fact]
    public async Task Cover_SteamGridDbDownloadsAndCaches()
    {
        RespondWithCover("image/png", PngBytes);
        var resolver = CreateResolver();

        var path = await resolver.ResolveAsync(RocketLeague, new GameUserData(), CancellationToken.None);

        Assert.Equal(Path.Combine(CoversDirectory, "epic_sugar.png"), path);
        Assert.Equal(PngBytes, File.ReadAllBytes(path!));
        Assert.Equal([SearchUrl, GridsUrl, ImageUrl], _http.Requests.Select(r => r.Url));
        Assert.All(_http.Requests.Take(2), r => Assert.Equal("Bearer test-schluessel", r.Authorization));
        Assert.Null(_http.Requests[2].Authorization);

        Assert.Equal(path, await resolver.ResolveAsync(RocketLeague, new GameUserData(), CancellationToken.None));
        Assert.Equal(3, _http.Requests.Count);
        Assert.Equal(path, resolver.FindLocal(RocketLeague, new GameUserData()));
    }

    [Fact]
    public async Task Cover_SteamGameLooksUpByAppId()
    {
        const string steamGridsUrl = "https://www.steamgriddb.com/api/v2/grids/steam/570?dimensions=600x900&types=static";
        _http.Respond(steamGridsUrl, Json($$"""{ "success": true, "data": [ { "id": 1, "url": "{{ImageUrl}}" } ] }"""));
        _http.Respond(ImageUrl, () => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(PngBytes) { Headers = { ContentType = new MediaTypeHeaderValue("image/png") } },
        });

        var path = await CreateResolver().ResolveAsync(Dota, new GameUserData(), CancellationToken.None);

        Assert.Equal(Path.Combine(CoversDirectory, "steam_570.png"), path);
        Assert.Equal([steamGridsUrl, ImageUrl], _http.Requests.Select(r => r.Url));
    }

    [Fact]
    public async Task Cover_ExtrasAreNeverSearched()
    {
        RespondWithCover("image/png", PngBytes);
        var moonlight = RocketLeague with { Id = "extra:moonlight", Title = "Haupt-PC", Source = GameSource.Extra };

        Assert.Null(await CreateResolver().ResolveAsync(moonlight, new GameUserData(), CancellationToken.None));
        Assert.Empty(_http.Requests);
    }

    [Fact]
    public async Task Cover_NoneMarkerSkipsLookup()
    {
        _http.Respond(SearchUrl, Json("""{ "success": true, "data": [] }"""));
        var resolver = CreateResolver();

        Assert.Null(await resolver.ResolveAsync(RocketLeague, new GameUserData(), CancellationToken.None));
        Assert.True(File.Exists(Path.Combine(CoversDirectory, "epic_sugar.none")));
        Assert.Single(_http.Requests);

        _time.Now = Now.AddDays(6);
        Assert.Null(await resolver.ResolveAsync(RocketLeague, new GameUserData(), CancellationToken.None));
        Assert.Single(_http.Requests);

        _time.Now = Now.AddDays(8);
        RespondWithCover("image/png", PngBytes);
        Assert.NotNull(await resolver.ResolveAsync(RocketLeague, new GameUserData(), CancellationToken.None));
        Assert.False(File.Exists(Path.Combine(CoversDirectory, "epic_sugar.none")));
    }

    [Theory]
    [InlineData("https://evil.example/grid.png", "image/png")]
    [InlineData("https://notsteamgriddb.com/grid.png", "image/png")]
    [InlineData("http://cdn2.steamgriddb.com/grid.png", "image/png")]
    [InlineData(ImageUrl, "text/html")]
    public async Task Cover_RejectsUntrustedImages(string imageUrl, string contentType)
    {
        RespondWithCover(contentType, PngBytes, imageUrl);

        Assert.Null(await CreateResolver().ResolveAsync(RocketLeague, new GameUserData(), CancellationToken.None));
        Assert.Empty(Directory.EnumerateFiles(CoversDirectory, "*.png"));
        Assert.True(File.Exists(Path.Combine(CoversDirectory, "epic_sugar.none")));
    }

    [Fact]
    public async Task Cover_RejectsMislabelledAndOversizedImages()
    {
        RespondWithCover("image/jpeg", PngBytes);
        Assert.Null(await CreateResolver().ResolveAsync(RocketLeague, new GameUserData(), CancellationToken.None));

        var huge = new byte[SteamGridDbClient.MaxImageBytes + 1];
        PngBytes.CopyTo(huge, 0);
        RespondWithCover("image/png", huge);
        _time.Now = Now.AddDays(8);
        Assert.Null(await CreateResolver().ResolveAsync(RocketLeague, new GameUserData(), CancellationToken.None));
    }

    [Fact]
    public async Task Cover_NetworkErrorLeavesNoMarker()
    {
        _http.Fail = new HttpRequestException("Netz nicht erreichbar");

        Assert.Null(await CreateResolver().ResolveAsync(RocketLeague, new GameUserData(), CancellationToken.None));
        Assert.False(File.Exists(Path.Combine(CoversDirectory, "epic_sugar.none")));
        Assert.Contains("Netz nicht erreichbar", File.ReadAllText(Path.Combine(_root, "test.log")));
    }

    [Fact]
    public async Task Cover_WithoutKeyNoLookup()
    {
        _secrets.SteamGridDbKey = " ";

        Assert.Null(await CreateResolver().ResolveAsync(RocketLeague, new GameUserData(), CancellationToken.None));
        Assert.Empty(_http.Requests);
    }

    [Theory]
    [InlineData("steam:570", "steam_570")]
    [InlineData("eaapp:origin.ofr.50.0004390", "eaapp_origin_ofr_50_0004390")]
    [InlineData("minecraft:lunar-client", "minecraft_lunar-client")]
    public void Cover_SafeId(string id, string expected) => Assert.Equal(expected, CoverResolver.SafeId(id));

    private CoverResolver CreateResolver()
    {
        var registry = new FakeRegistry().AddKey(RegistryRoot.CurrentUser, @"Software\Valve\Steam", ("SteamPath", "c:/program files (x86)/steam"));
        var client = new SteamGridDbClient(_http, _secrets);
        var log = new FileLog(Path.Combine(_root, "test.log"));
        Directory.CreateDirectory(_root);
        return new CoverResolver(_files, registry, new AppPaths(_root), client, _time, log);
    }

    private void RespondWithCover(string contentType, byte[] image, string imageUrl = ImageUrl)
    {
        _http.Respond(SearchUrl, Json("""{ "success": true, "data": [ { "id": 5247, "name": "Rocket League®", "types": ["steam", "epic"], "verified": true } ] }"""));
        _http.Respond(GridsUrl, Json($$"""{ "success": true, "page": 0, "total": 1, "data": [ { "id": 81273, "score": 3, "style": "alternate", "width": 600, "height": 900, "nsfw": false, "mime": "image/png", "url": "{{imageUrl}}" } ] }"""));
        _http.Respond(imageUrl, () =>
        {
            var content = new ByteArrayContent(image);
            content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });
    }

    private static Func<HttpResponseMessage> Json(string body) =>
        () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed record SentRequest(string Url, string? Authorization);

    private sealed class FakeHttpHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, Func<HttpResponseMessage>> _responses = new(StringComparer.Ordinal);

        public List<SentRequest> Requests { get; } = [];
        public Exception? Fail { get; set; }

        public void Respond(string url, Func<HttpResponseMessage> response) => _responses[url] = response;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.AbsoluteUri;
            Requests.Add(new SentRequest(url, request.Headers.Authorization?.ToString()));
            if (Fail is not null) throw Fail;
            var response = _responses.TryGetValue(url, out var create) ? create() : new HttpResponseMessage(HttpStatusCode.NotFound);
            response.RequestMessage = request;
            return Task.FromResult(response);
        }
    }

    private sealed class FakeTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
