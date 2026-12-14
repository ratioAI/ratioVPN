using System.Collections.Concurrent;
using RatioConsole.Core.Diagnostics;
using RatioConsole.Core.Settings;

namespace RatioConsole.Core.Library;

/// <summary>
/// Die Bibliothek der Konsole: scannt im Hintergrund, hält die Nutzerdaten in library.json und lädt fehlende Cover nach.
/// Es läuft immer nur ein Scan; wer während eines Scans neu scannen lässt, bekommt genau einen weiteren Durchlauf.
/// </summary>
public sealed class LibraryService : ILibrary, IDisposable
{
    /// <summary>Mehr parallele Anfragen machen SteamGridDB nicht schneller, nur unfreundlicher.</summary>
    public const int ParallelCoverLookups = 2;

    /// <summary>Nachgeladene Cover melden sich höchstens so oft, damit die Oberfläche nicht bei jedem Bild neu aufbaut.</summary>
    public static readonly TimeSpan CoverChangedInterval = TimeSpan.FromSeconds(2);

    private readonly IReadOnlyList<ILibraryScanner> _scanners;
    private readonly LibrarySettings _settings;
    private readonly LibraryStateStore _state;
    private readonly ICoverSource _covers;
    private readonly FileLog _log;
    private readonly TimeProvider _time;
    private readonly object _scanLock = new();
    private readonly object _announceLock = new();
    private bool _isScanning;
    private TaskCompletionSource? _nextScan;
    private CancellationTokenSource _coverLookup = new();
    private volatile IReadOnlyList<GameEntry> _games = [];
    private volatile ConcurrentDictionary<string, string> _coverPaths = new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset _lastCoverAnnouncement = DateTimeOffset.MinValue;
    private bool _isCoverAnnouncementPending;

    public LibraryService(IReadOnlyList<ILibraryScanner> scanners, LibrarySettings settings, LibraryStateStore state,
        ICoverSource covers, FileLog log, TimeProvider time)
    {
        _scanners = scanners;
        _settings = settings;
        _state = state;
        _covers = covers;
        _log = log;
        _time = time;
    }

    public IReadOnlyList<GameEntry> Games => _games;

    /// <summary>Kommt aus dem Scan-Thread, aus der Cover-Suche oder vom Aufrufer von <see cref="Update"/>.</summary>
    public event Action? Changed;

    /// <summary>Die laufende oder letzte Cover-Suche; für Tests, die auf das Ende warten.</summary>
    internal Task CoverPass { get; private set; } = Task.CompletedTask;

    public GameUserData DataFor(string gameId) => _state.Get(gameId);

    /// <summary>Lokaler Pfad des Covers aus Scan oder Nachladen; null, solange keines gefunden ist.</summary>
    public string? CoverPathFor(string gameId) => _coverPaths.TryGetValue(gameId, out var path) ? path : null;

    public void Update(string gameId, Action<GameUserData> change)
    {
        _state.Update(gameId, change);
        try
        {
            _state.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Write($"library.json nicht gespeichert: {ex.Message}");
        }
        Changed?.Invoke();
    }

    /// <summary>Erster Scan beim Start. Niemand wartet darauf; einen Fehler schreibt der Scan selbst ins Protokoll.</summary>
    public void Start() => _ = RescanAsync();

    public Task RescanAsync(CancellationToken cancellationToken = default)
    {
        Task scan;
        lock (_scanLock)
        {
            if (_isScanning)
            {
                _nextScan ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                scan = _nextScan.Task;
            }
            else
            {
                _isScanning = true;
                var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Task.Run(() => RunScans(first));
                scan = first.Task;
            }
        }
        return scan.WaitAsync(cancellationToken);
    }

    public void Dispose() => _coverLookup.Cancel();

    private void RunScans(TaskCompletionSource current)
    {
        while (true)
        {
            try
            {
                ScanOnce();
                current.SetResult();
            }
            catch (Exception ex)
            {
                // Ein Fehler in einem Scanner darf den Dienst nicht anhalten: protokollieren, dem Aufrufer melden, weiter.
                _log.Write($"Bibliothek: Scan fehlgeschlagen: {ex}");
                current.SetException(ex);
            }

            lock (_scanLock)
            {
                if (_nextScan is null)
                {
                    _isScanning = false;
                    return;
                }
                current = _nextScan;
                _nextScan = null;
            }
        }
    }

    private void ScanOnce()
    {
        var result = LibraryCatalog.Scan(_scanners, _settings);
        foreach (var problem in result.Problems)
            _log.Write($"Bibliothek, {GameMeta.SourceName(problem.Source)}: {problem.Message}");

        var covers = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var missing = new List<GameEntry>();
        foreach (var game in result.Games)
        {
            if (_covers.FindLocal(game, _state.Get(game.Id)) is { } path) covers[game.Id] = path;
            else missing.Add(game);
        }

        _games = result.Games;
        _coverPaths = covers;
        _log.Write($"Bibliothek: {result.Games.Count} Spiele, {missing.Count} ohne lokales Cover");
        Changed?.Invoke();
        StartCoverPass(missing, covers);
    }

    /// <summary>Eine neue Suche ersetzt die alte; deren Ergebnisse landen in einer Liste, die niemand mehr liest.</summary>
    private void StartCoverPass(IReadOnlyList<GameEntry> missing, ConcurrentDictionary<string, string> covers)
    {
        _coverLookup.Cancel();
        _coverLookup = new CancellationTokenSource();
        var token = _coverLookup.Token;
        CoverPass = missing.Count == 0 ? Task.CompletedTask : Task.Run(() => ResolveCoversAsync(missing, covers, token));
    }

    private async Task ResolveCoversAsync(IReadOnlyList<GameEntry> games, ConcurrentDictionary<string, string> covers, CancellationToken token)
    {
        var options = new ParallelOptions { MaxDegreeOfParallelism = ParallelCoverLookups, CancellationToken = token };
        try
        {
            await Parallel.ForEachAsync(games, options, async (game, cancel) =>
            {
                if (await _covers.ResolveAsync(game, _state.Get(game.Id), cancel) is not { } path) return;
                covers[game.Id] = path;
                AnnounceCover();
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Ein neuer Scan hat eine neue Suche gestartet; diese hier ist überholt.
            return;
        }
        catch (Exception ex)
        {
            // Ohne nachgeladene Cover geht es mit erzeugten weiter; der Fehler gehört trotzdem ins Protokoll.
            _log.Write($"Bibliothek: Cover-Suche abgebrochen: {ex}");
        }
        FlushCoverAnnouncement();
    }

    /// <summary>Meldet ein neues Cover sofort, außer es wurde gerade erst gemeldet; dann wartet die Meldung auf die nächste.</summary>
    private void AnnounceCover()
    {
        lock (_announceLock)
        {
            var now = _time.GetUtcNow();
            if (now - _lastCoverAnnouncement < CoverChangedInterval)
            {
                _isCoverAnnouncementPending = true;
                return;
            }
            MarkCoversAnnounced(now);
        }
        Changed?.Invoke();
    }

    /// <summary>Am Ende der Suche kommt jede noch wartende Meldung heraus.</summary>
    private void FlushCoverAnnouncement()
    {
        lock (_announceLock)
        {
            if (!_isCoverAnnouncementPending) return;
            MarkCoversAnnounced(_time.GetUtcNow());
        }
        Changed?.Invoke();
    }

    private void MarkCoversAnnounced(DateTimeOffset now)
    {
        _lastCoverAnnouncement = now;
        _isCoverAnnouncementPending = false;
    }
}
