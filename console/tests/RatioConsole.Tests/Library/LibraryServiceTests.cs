using System.Collections.Concurrent;
using RatioConsole.Core.Diagnostics;
using RatioConsole.Core.Library;
using RatioConsole.Core.Settings;

namespace RatioConsole.Tests.Library;

public sealed class LibraryServiceTests : IDisposable
{
    /// <summary>Nur eine Obergrenze gegen hängende Tests; im Normalfall ist alles nach Millisekunden fertig.</summary>
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(10);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ratioconsole-tests-" + Guid.NewGuid().ToString("N"));
    private readonly FakeCovers _covers = new();
    private readonly FixedTime _time = new(new DateTimeOffset(2026, 12, 14, 20, 0, 0, TimeSpan.Zero));

    public LibraryServiceTests() => Directory.CreateDirectory(_dir);

    private string StatePath => Path.Combine(_dir, "library.json");
    private string LogPath => Path.Combine(_dir, "test.log");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public async Task Library_ScanPublishesGamesAndRaisesChanged()
    {
        using var library = Create(new TestScanner(GameSource.Steam, Game("steam:1145360", "Hades"), Game("steam:570", "Dota 2")));
        int changes = 0;
        library.Changed += () => Interlocked.Increment(ref changes);

        await library.RescanAsync();

        Assert.Equal(["Dota 2", "Hades"], library.Games.Select(g => g.Title));
        Assert.Equal(1, changes);
    }

    [Fact]
    public async Task Library_RescanDuringScanRunsExactlyOnceMore()
    {
        var scanner = new TestScanner(GameSource.Steam, Game("steam:570", "Dota 2")) { IsBlocking = true };
        using var library = Create(scanner);

        var first = library.RescanAsync();
        Assert.True(scanner.Entered.Wait(WaitLimit));
        var second = library.RescanAsync();
        var third = library.RescanAsync();
        Assert.Equal(1, scanner.Calls);
        scanner.Release();

        await Task.WhenAll(first, second, third).WaitAsync(WaitLimit);
        Assert.Equal(2, scanner.Calls);
    }

    [Fact]
    public async Task Library_ScanFailureIsLoggedAndNextScanWorks()
    {
        int calls = 0;
        var scanner = new TestScanner(GameSource.Steam, _ => ++calls == 1
            ? throw new InvalidOperationException("Scanner kaputt")
            : [Game("steam:570", "Dota 2")]);
        using var library = Create(scanner);

        await Assert.ThrowsAsync<InvalidOperationException>(() => library.RescanAsync());
        await library.RescanAsync();

        Assert.Single(library.Games);
        Assert.Contains("Scanner kaputt", File.ReadAllText(LogPath));
    }

    [Fact]
    public async Task Library_ScanProblemsAreLogged()
    {
        var scanner = new TestScanner(GameSource.Manual, problems =>
        {
            problems.Add(new ScanProblem(GameSource.Manual, "Datei für „Schlier Party“ fehlt"));
            return [Game("manual:a1", "Schlier Party")];
        });
        using var library = Create(scanner);

        await library.RescanAsync();

        Assert.Contains("Datei für „Schlier Party“ fehlt", File.ReadAllText(LogPath));
    }

    [Fact]
    public async Task Library_DisabledSourceIsNotScanned()
    {
        var epic = new TestScanner(GameSource.Epic, Game("epic:fn", "Fortnite"));
        using var library = Create(new LibrarySettings { DisabledSources = [GameSource.Epic] }, epic);

        await library.RescanAsync();

        Assert.Empty(library.Games);
        Assert.Equal(0, epic.Calls);
    }

    [Fact]
    public void Library_UpdateSavesAndRaisesChanged()
    {
        using var library = Create(new TestScanner(GameSource.Steam));
        int changes = 0;
        library.Changed += () => changes++;

        library.Update("steam:570", data => data.Favorite = true);

        Assert.True(library.DataFor("steam:570").Favorite);
        Assert.Equal(1, changes);
        Assert.True(new LibraryStateStore(StatePath).Get("steam:570").Favorite);
    }

    [Fact]
    public async Task Library_LocalCoversKnownRightAfterScan()
    {
        _covers.Local["steam:570"] = "/covers/dota.jpg";
        using var library = Create(new TestScanner(GameSource.Steam, Game("steam:570", "Dota 2"), Game("steam:1145360", "Hades")));

        await library.RescanAsync();
        await library.CoverPass.WaitAsync(WaitLimit);

        Assert.Equal("/covers/dota.jpg", library.CoverPathFor("steam:570"));
        Assert.Null(library.CoverPathFor("steam:1145360"));
        Assert.Equal(["steam:1145360"], _covers.Looked);
    }

    [Fact]
    public async Task Library_MissingCoversResolvedTwoAtATime()
    {
        var games = Enumerable.Range(1, 5).Select(i => Game($"steam:{i}", $"Spiel {i}")).ToArray();
        foreach (var game in games) _covers.Remote[game.Id] = $"/covers/{game.Id}.jpg";
        _covers.IsHeld = true;
        using var library = Create(new TestScanner(GameSource.Steam, games));

        await library.RescanAsync();
        Assert.True(_covers.Started.Wait(WaitLimit));
        Assert.True(_covers.Started.Wait(WaitLimit));
        _covers.ReleaseAll();
        await library.CoverPass.WaitAsync(WaitLimit);

        Assert.Equal(2, _covers.MaxActive);
        Assert.All(games, game => Assert.Equal($"/covers/{game.Id}.jpg", library.CoverPathFor(game.Id)));
    }

    [Fact]
    public async Task Library_NewCoversRaiseChangedWithoutFlooding()
    {
        var games = Enumerable.Range(1, 3).Select(i => Game($"steam:{i}", $"Spiel {i}")).ToArray();
        foreach (var game in games) _covers.Remote[game.Id] = $"/covers/{game.Id}.jpg";
        using var library = Create(new TestScanner(GameSource.Steam, games));
        int changes = 0;
        library.Changed += () => Interlocked.Increment(ref changes);

        await library.RescanAsync();
        await library.CoverPass.WaitAsync(WaitLimit);

        // Scan, erstes Cover sofort, die übrigen gesammelt am Ende (die Uhr steht still).
        Assert.Equal(3, changes);
    }

    [Fact]
    public async Task Library_NewScanCancelsRunningCoverLookups()
    {
        _covers.Remote["steam:570"] = "/covers/dota.jpg";
        _covers.IsHeld = true;
        using var library = Create(new TestScanner(GameSource.Steam, Game("steam:570", "Dota 2")));

        await library.RescanAsync();
        var firstPass = library.CoverPass;
        Assert.True(_covers.Started.Wait(WaitLimit));
        await library.RescanAsync();

        await firstPass.WaitAsync(WaitLimit);
        Assert.Null(library.CoverPathFor("steam:570"));
        _covers.ReleaseAll();
        await library.CoverPass.WaitAsync(WaitLimit);
        Assert.Equal("/covers/dota.jpg", library.CoverPathFor("steam:570"));
    }

    private LibraryService Create(params ILibraryScanner[] scanners) => Create(new LibrarySettings(), scanners);

    private LibraryService Create(LibrarySettings settings, params ILibraryScanner[] scanners) =>
        new(scanners, settings, new LibraryStateStore(StatePath), _covers, new FileLog(LogPath), _time);

    private static GameEntry Game(string id, string title) => new()
    {
        Id = id,
        Title = title,
        Source = GameSource.Steam,
        Launch = LaunchTarget.ForUri("about:blank"),
    };

    private sealed class TestScanner : ILibraryScanner
    {
        private readonly Func<ICollection<ScanProblem>, IEnumerable<GameEntry>> _scan;
        private readonly ManualResetEventSlim _gate = new(false);
        private int _calls;

        public TestScanner(GameSource source, params GameEntry[] games) : this(source, _ => games) { }

        public TestScanner(GameSource source, Func<ICollection<ScanProblem>, IEnumerable<GameEntry>> scan)
        {
            Source = source;
            _scan = scan;
        }

        public GameSource Source { get; }
        public int Calls => Volatile.Read(ref _calls);
        public bool IsBlocking { get; init; }
        public ManualResetEventSlim Entered { get; } = new(false);

        public void Release() => _gate.Set();

        public IEnumerable<GameEntry> Scan(ICollection<ScanProblem> problems)
        {
            Interlocked.Increment(ref _calls);
            Entered.Set();
            if (IsBlocking && !_gate.Wait(WaitLimit)) throw new TimeoutException("Scanner wurde nie freigegeben.");
            return _scan(problems);
        }
    }

    private sealed class FakeCovers : ICoverSource
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly object _lock = new();
        private int _active;
        private int _maxActive;

        public Dictionary<string, string> Local { get; } = [];
        public ConcurrentDictionary<string, string> Remote { get; } = new();
        public ConcurrentQueue<string> Looked { get; } = new();
        public SemaphoreSlim Started { get; } = new(0);
        public bool IsHeld { get; set; }
        public int MaxActive
        {
            get
            {
                lock (_lock) return _maxActive;
            }
        }

        public void ReleaseAll() => _release.TrySetResult();

        public string? FindLocal(GameEntry game, GameUserData data) => Local.GetValueOrDefault(game.Id);

        public async Task<string?> ResolveAsync(GameEntry game, GameUserData data, CancellationToken cancellationToken)
        {
            lock (_lock) _maxActive = Math.Max(_maxActive, ++_active);
            Looked.Enqueue(game.Id);
            Started.Release();
            try
            {
                if (IsHeld) await _release.Task.WaitAsync(cancellationToken);
                return Remote.GetValueOrDefault(game.Id);
            }
            finally
            {
                lock (_lock) _active--;
            }
        }
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
