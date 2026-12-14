using System.Text.Json;
using RatioConsole.Core.Library;
using RatioConsole.Core.Settings;

namespace RatioConsole.Tests.Library;

public sealed class LibraryCatalogTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ratioconsole-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Catalog_DisabledSourceSkipped()
    {
        var steam = new StubScanner(GameSource.Steam, Game("steam:570", "Dota 2"));
        var epic = new StubScanner(GameSource.Epic, Game("epic:sugar", "Rocket League"));
        var settings = new LibrarySettings { DisabledSources = [GameSource.Epic] };

        var result = LibraryCatalog.Scan([steam, epic], settings);

        Assert.Equal(["steam:570"], result.Games.Select(g => g.Id));
        Assert.Equal(0, epic.Calls);
    }

    [Fact]
    public void Catalog_DuplicateIdsMerged()
    {
        var first = new StubScanner(GameSource.Steam, Game("steam:570", "Dota 2"), Game("steam:292030", "the Witcher 3"));
        var second = new StubScanner(GameSource.Steam, Game("STEAM:570", "Dota 2 (alt)"), Game("steam:1145360", "Hades"));

        var result = LibraryCatalog.Scan([first, second], new LibrarySettings());

        Assert.Equal(["Dota 2", "Hades", "the Witcher 3"], result.Games.Select(g => g.Title));
        Assert.Empty(result.Problems);
    }

    [Fact]
    public void Catalog_StoreCopyWinsOverPublisherLauncher()
    {
        var steam = new StubScanner(GameSource.Steam,
            Game("steam:2208920", "Assassin's Creed Valhalla") with { InstallDirectory = @"D:\SteamLibrary\steamapps\common\Assassin's Creed Valhalla" });
        var ubisoft = new StubScanner(GameSource.Ubisoft,
            Game("ubisoft:13504", "Assassin's Creed Valhalla") with
            {
                Source = GameSource.Ubisoft,
                InstallDirectory = @"d:/steamlibrary/steamapps/common/Assassin's Creed Valhalla/",
            },
            Game("ubisoft:5059", "Anno 1800") with { Source = GameSource.Ubisoft, InstallDirectory = @"C:\Games\Anno 1800" });

        var result = LibraryCatalog.Scan([steam, ubisoft], new LibrarySettings());

        Assert.Equal(["ubisoft:5059", "steam:2208920"], result.Games.Select(g => g.Id));
    }

    [Fact]
    public void Catalog_BrokenScannerReportedNotThrown()
    {
        var broken = new StubScanner(GameSource.Riot, () => throw new JsonException("Unerwartetes Ende"));
        var locked = new StubScanner(GameSource.Gog, () => throw new UnauthorizedAccessException("Zugriff verweigert"));
        var reporting = new StubScanner(GameSource.Manual, problems =>
        {
            problems.Add(new ScanProblem(GameSource.Manual, "Datei fehlt"));
            return [Game("manual:a1", "Schlier Party")];
        });

        var result = LibraryCatalog.Scan([broken, locked, reporting], new LibrarySettings());

        Assert.Equal(["manual:a1"], result.Games.Select(g => g.Id));
        Assert.Equal([GameSource.Riot, GameSource.Gog, GameSource.Manual], result.Problems.Select(p => p.Source));
        Assert.Contains("Unerwartetes Ende", result.Problems[0].Message);
    }

    [Fact]
    public void Catalog_ProgrammingErrorsAreNotHidden()
    {
        var buggy = new StubScanner(GameSource.Steam, () => throw new InvalidOperationException("Fehler im Scanner"));

        Assert.Throws<InvalidOperationException>(() => LibraryCatalog.Scan([buggy], new LibrarySettings()));
    }

    [Fact]
    public void StateStore_RoundTrip()
    {
        var path = Path.Combine(_dir, "library.json");
        var played = new DateTimeOffset(2026, 12, 13, 21, 0, 0, TimeSpan.FromHours(1));
        var store = new LibraryStateStore(path);
        store.Update("steam:570", data =>
        {
            data.Favorite = true;
            data.PlaySeconds += 3600;
            data.LastPlayed = played;
            data.CustomCover = @"D:\Cover\dota.png";
        });
        store.Update("steam:570", data => data.PlaySeconds += 60);
        store.Save();

        var reloaded = new LibraryStateStore(path);
        var dota = reloaded.Get("steam:570");

        Assert.True(dota.Favorite);
        Assert.Equal(3660, dota.PlaySeconds);
        Assert.Equal(played, dota.LastPlayed);
        Assert.Equal(@"D:\Cover\dota.png", dota.CustomCover);
        Assert.False(reloaded.Get("epic:sugar").Favorite);
        Assert.Null(reloaded.LoadProblem);
        Assert.Contains("\"games\"", File.ReadAllText(path));
    }

    [Fact]
    public void StateStore_BrokenFileStartsEmptyAndKeepsCopy()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "library.json");
        File.WriteAllText(path, "{ \"games\": { \"steam:570\": { \"favorite\": tr");

        var store = new LibraryStateStore(path);

        Assert.False(store.Get("steam:570").Favorite);
        Assert.NotNull(store.LoadProblem);
        Assert.True(File.Exists(path + ".bad"));
    }

    [Fact]
    public void StateStore_NullEntriesIgnored()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "library.json");
        File.WriteAllText(path, "{ \"games\": { \"steam:570\": null } }");

        var store = new LibraryStateStore(path);
        store.Update("steam:570", data => data.Party = true);

        Assert.True(store.Get("steam:570").Party);
    }

    private static GameEntry Game(string id, string title) => new()
    {
        Id = id,
        Title = title,
        Source = GameSource.Steam,
        Launch = LaunchTarget.ForUri("about:blank"),
    };

    private sealed class StubScanner : ILibraryScanner
    {
        private readonly Func<ICollection<ScanProblem>, IEnumerable<GameEntry>> _scan;

        public StubScanner(GameSource source, params GameEntry[] games) : this(source, _ => games) { }

        public StubScanner(GameSource source, Func<IEnumerable<GameEntry>> scan) : this(source, _ => scan()) { }

        public StubScanner(GameSource source, Func<ICollection<ScanProblem>, IEnumerable<GameEntry>> scan)
        {
            Source = source;
            _scan = scan;
        }

        public GameSource Source { get; }
        public int Calls { get; private set; }

        public IEnumerable<GameEntry> Scan(ICollection<ScanProblem> problems)
        {
            Calls++;
            return _scan(problems);
        }
    }
}
