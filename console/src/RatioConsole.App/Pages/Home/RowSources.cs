using System;
using System.Collections.Generic;
using System.Linq;
using RatioConsole.App.Controls;
using RatioConsole.App.Services;
using RatioConsole.App.Theme;
using RatioConsole.Core.Library;

namespace RatioConsole.App.Pages.Home;

/// <summary>Reihen aus der Bibliothek: Weiterspielen, Alle Spiele (mit „Alle“ am Ende) und Party.</summary>
public sealed class LibraryRowSource : IHomeRowSource
{
    public const int RecentCount = 12;
    public const int AllRowCount = 30;

    private readonly ConsoleContext _context;

    public LibraryRowSource(ConsoleContext context)
    {
        _context = context;
        context.Library.Changed += () => Changed?.Invoke();
    }

    public int Order => 0;

    public event Action? Changed;

    public IEnumerable<HomeRowModel> Build()
    {
        var now = DateTimeOffset.Now;
        var visible = _context.Library.Games
            .Select(g => (Game: g, Data: _context.Library.DataFor(g.Id)))
            .Where(x => !x.Data.Hidden)
            .ToList();

        var recent = visible.Where(x => x.Data.LastPlayed is not null)
            .OrderByDescending(x => x.Data.LastPlayed)
            .Take(RecentCount)
            .Select(x => GameTile(x.Game, x.Data, now, "recent"))
            .ToList();
        yield return new HomeRowModel("recent", "Weiterspielen", recent);

        var all = visible.OrderByDescending(x => x.Data.Favorite)
            .ThenBy(x => x.Game.Title, StringComparer.CurrentCultureIgnoreCase)
            .Take(AllRowCount)
            .Select(x => GameTile(x.Game, x.Data, now, "all"))
            .ToList();
        if (_context.CreateLibraryPage is { } createLibrary && visible.Count > 0)
        {
            all.Add(new HomeTileModel
            {
                Key = "all:more",
                Title = "Alle",
                Glyph = Icons.Library,
                Meta = $"{visible.Count} Spiele",
                Shape = TileShape.Portrait,
                Activate = () => _context.Navigator.Navigate(createLibrary()),
            });
        }
        yield return new HomeRowModel("all", "Alle Spiele", all);

        var party = visible.Where(x => x.Data.Party)
            .OrderBy(x => x.Game.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(x => GameTile(x.Game, x.Data, now, "party"))
            .ToList();
        yield return new HomeRowModel("party", "Party", party);
    }

    private HomeTileModel GameTile(GameEntry game, GameUserData data, DateTimeOffset now, string row) => new()
    {
        Key = $"{row}:{game.Id}",
        Title = game.Title,
        Meta = GameMeta.Describe(game.Source, data, now),
        ImagePath = data.CustomCover ?? _context.CoverPathFor(game) ?? game.CoverPath,
        Badge = data.Favorite ? Icons.Star : null,
        Shape = TileShape.Portrait,
        ActionText = "Spielen",
        Activate = () => _ = _context.Launcher.LaunchAsync(game),
        ShowOptions = _context.ShowGameOptions is { } show ? () => show(game) : null,
    };
}

/// <summary>Web-Reihe: Suche und die Schnellkacheln aus den Einstellungen.</summary>
public sealed class WebRowSource : IHomeRowSource
{
    private readonly ConsoleContext _context;

    public WebRowSource(ConsoleContext context) => _context = context;

    public int Order => 20;

    public event Action? Changed;

    public void Refresh() => Changed?.Invoke();

    public IEnumerable<HomeRowModel> Build()
    {
        var tiles = new List<HomeTileModel>
        {
            new()
            {
                Key = "web:search",
                Title = "Suchen",
                Glyph = Icons.Search,
                Meta = "Browser über Ratio VPN",
                Shape = TileShape.Wide,
                Activate = () => _context.Browser.Open(),
            },
        };
        foreach (var quick in _context.Settings.Browser.QuickTiles)
        {
            tiles.Add(new HomeTileModel
            {
                Key = "web:" + quick.Url,
                Title = quick.Title,
                Meta = HostOf(quick.Url),
                Shape = TileShape.Wide,
                Activate = () => _context.Browser.Open(quick.Url),
            });
        }
        yield return new HomeRowModel("web", "Web", tiles);
    }

    private static string HostOf(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : url;
}

/// <summary>System-Reihe: Einstellungen und Ein/Aus.</summary>
public sealed class SystemRowSource : IHomeRowSource
{
    private readonly ConsoleContext _context;

    public SystemRowSource(ConsoleContext context) => _context = context;

    public int Order => 100;

    /// <summary>Die System-Reihe ändert sich nie.</summary>
    public event Action? Changed
    {
        add { }
        remove { }
    }

    public IEnumerable<HomeRowModel> Build()
    {
        yield return new HomeRowModel("system", "System",
        [
            new()
            {
                Key = "system:settings",
                Title = "Einstellungen",
                Glyph = Icons.Settings,
                Shape = TileShape.Square,
                Activate = () => _context.Navigator.Navigate(_context.CreateSettingsPage()),
            },
            new()
            {
                Key = "system:power",
                Title = "Ein/Aus",
                Glyph = Icons.Power,
                Shape = TileShape.Square,
                Activate = _context.ShowPowerMenu,
            },
        ]);
    }
}
