using RatioConsole.Core.Library;

namespace RatioConsole.Tests.Library;

public class LibraryFilterTests
{
    private static readonly (GameEntry Game, GameUserData Data)[] Library =
    [
        (Game("steam:1", "hades", GameSource.Steam), new GameUserData { Favorite = true }),
        (Game("steam:2", "Celeste", GameSource.Steam), new GameUserData { Hidden = true }),
        (Game("gog:3", "Abenteuer im Hafen", GameSource.Gog), new GameUserData()),
        (Game("manual:4", "Bastelspiel", GameSource.Manual), new GameUserData { Hidden = true, Favorite = true }),
        (Game("steam:5", "Baba Is You", GameSource.Steam), new GameUserData { Favorite = true }),
    ];

    [Fact]
    public void Filter_ChipsForSourcesWithVisibleGames()
    {
        var filters = LibraryFilter.AvailableFor(Library);

        Assert.Equal(["Alle", "Favoriten", "Steam", "GOG", "Ausgeblendet"], filters.Select(f => f.Label));
    }

    [Fact]
    public void Filter_HiddenChipOnlyWhenSomethingIsHidden()
    {
        var visible = Library.Where(entry => !entry.Data.Hidden);

        var filters = LibraryFilter.AvailableFor(visible);

        Assert.DoesNotContain(LibraryFilter.Hidden, filters);
        Assert.Equal(LibraryFilter.All, filters[0]);
    }

    [Fact]
    public void Filter_AppliesAndSortsByTitle()
    {
        Assert.Equal(["Abenteuer im Hafen", "Baba Is You", "hades"], Titles(LibraryFilter.All));
        Assert.Equal(["Baba Is You", "hades"], Titles(LibraryFilter.Favorites));
        Assert.Equal(["Baba Is You", "hades"], Titles(LibraryFilter.ForSource(GameSource.Steam)));
        Assert.Equal(["Bastelspiel", "Celeste"], Titles(LibraryFilter.Hidden));
    }

    [Fact]
    public void Filter_EqualByKindAndSource()
    {
        Assert.Equal(LibraryFilter.ForSource(GameSource.Gog), LibraryFilter.ForSource(GameSource.Gog));
        Assert.NotEqual(LibraryFilter.ForSource(GameSource.Gog), LibraryFilter.ForSource(GameSource.Epic));
    }

    private static IEnumerable<string> Titles(LibraryFilter filter) => filter.Apply(Library).Select(game => game.Title);

    private static GameEntry Game(string id, string title, GameSource source) => new()
    {
        Id = id,
        Title = title,
        Source = source,
        Launch = LaunchTarget.ForUri("about:blank"),
    };
}
