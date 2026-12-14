namespace RatioConsole.Core.Library;

public enum LibraryFilterKind
{
    All,
    Favorites,
    Source,
    Hidden,
}

/// <summary>Ein Filter-Chip der Bibliothek. Alle außer „Ausgeblendet“ zeigen nur sichtbare Spiele.</summary>
public sealed record LibraryFilter(LibraryFilterKind Kind, GameSource? Source = null)
{
    public static readonly LibraryFilter All = new(LibraryFilterKind.All);
    public static readonly LibraryFilter Favorites = new(LibraryFilterKind.Favorites);
    public static readonly LibraryFilter Hidden = new(LibraryFilterKind.Hidden);

    public static LibraryFilter ForSource(GameSource source) => new(LibraryFilterKind.Source, source);

    public string Label => Kind switch
    {
        LibraryFilterKind.All => "Alle",
        LibraryFilterKind.Favorites => "Favoriten",
        LibraryFilterKind.Hidden => "Ausgeblendet",
        _ => GameMeta.SourceName(Source.GetValueOrDefault()),
    };

    /// <summary>
    /// Alle und Favoriten immer, dann jede Quelle mit sichtbaren Spielen in fester Reihenfolge. „Ausgeblendet“ nur, wenn
    /// etwas ausgeblendet ist, damit man es wieder einblenden kann.
    /// </summary>
    public static IReadOnlyList<LibraryFilter> AvailableFor(IEnumerable<(GameEntry Game, GameUserData Data)> games)
    {
        var list = games.ToList();
        var filters = new List<LibraryFilter> { All, Favorites };
        filters.AddRange(list
            .Where(entry => !entry.Data.Hidden)
            .Select(entry => entry.Game.Source)
            .Distinct()
            .Order()
            .Select(ForSource));
        if (list.Any(entry => entry.Data.Hidden)) filters.Add(Hidden);
        return filters;
    }

    public bool Matches(GameEntry game, GameUserData data) => Kind switch
    {
        LibraryFilterKind.Hidden => data.Hidden,
        _ when data.Hidden => false,
        LibraryFilterKind.Favorites => data.Favorite,
        LibraryFilterKind.Source => game.Source == Source,
        _ => true,
    };

    /// <summary>Passende Spiele nach Titel sortiert, wie man sie in einem Raster sucht.</summary>
    public IReadOnlyList<GameEntry> Apply(IEnumerable<(GameEntry Game, GameUserData Data)> games) =>
        games.Where(entry => Matches(entry.Game, entry.Data))
            .Select(entry => entry.Game)
            .OrderBy(game => game.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
}
