using RatioConsole.Core.Settings;

namespace RatioConsole.Core.Library;

/// <summary>Inhalt von library.json: Nutzerdaten je Spiel-ID.</summary>
public sealed class LibraryState
{
    public Dictionary<string, GameUserData> Games { get; set; } = [];
}

/// <summary>
/// Hält library.json im Speicher. Spielzeit kommt aus dem Hintergrund, Favoriten aus der Oberfläche; deshalb läuft
/// jeder Zugriff unter einer Sperre.
/// </summary>
public sealed class LibraryStateStore
{
    private readonly JsonFileStore<LibraryState> _store;
    private readonly LibraryState _state;
    private readonly object _lock = new();

    public LibraryStateStore(string path)
    {
        _store = new JsonFileStore<LibraryState>(path);
        _state = _store.Load();
        LoadProblem = _store.LastProblem;
        RemoveEmptyEntries(_state);
    }

    /// <summary>Warum beim Laden leer begonnen wurde (Datei beschädigt); null, wenn alles gelesen wurde.</summary>
    public string? LoadProblem { get; }

    /// <summary>Die gespeicherten Daten oder Standardwerte. Ändern nur über <see cref="Update"/>, damit nichts verloren geht.</summary>
    public GameUserData Get(string gameId)
    {
        lock (_lock)
        {
            return _state.Games.TryGetValue(gameId, out var data) ? data : new GameUserData();
        }
    }

    public void Update(string gameId, Action<GameUserData> change)
    {
        lock (_lock)
        {
            if (!_state.Games.TryGetValue(gameId, out var data))
            {
                data = new GameUserData();
                _state.Games[gameId] = data;
            }
            change(data);
        }
    }

    public void Save()
    {
        lock (_lock)
        {
            _store.Save(_state);
        }
    }

    /// <summary>Eine von Hand bearbeitete Datei kann „null“ statt eines Eintrags enthalten.</summary>
    private static void RemoveEmptyEntries(LibraryState state)
    {
        state.Games ??= [];
        foreach (var id in state.Games.Where(pair => pair.Value is null).Select(pair => pair.Key).ToList())
            state.Games.Remove(id);
    }
}
