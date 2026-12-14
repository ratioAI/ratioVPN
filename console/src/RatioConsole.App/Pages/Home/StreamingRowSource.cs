using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using RatioConsole.App.Controls;
using RatioConsole.App.Services;
using RatioConsole.Core.Streaming;

namespace RatioConsole.App.Pages.Home;

/// <summary>Streaming-Reihe: je Dienst eine Kachel mit dem Namen auf Markenfarbe; X öffnet VPN-Wahl und Ausblenden.</summary>
public sealed class StreamingRowSource : IHomeRowSource
{
    public const string RowKey = "streaming";

    private readonly ConsoleContext _context;
    private readonly IStreamingLauncher _launcher;

    public StreamingRowSource(ConsoleContext context, IStreamingLauncher launcher)
    {
        _context = context;
        _launcher = launcher;
    }

    public int Order => 10;

    public event Action? Changed;

    /// <summary>Nach geänderten Streaming-Einstellungen, auch von außerhalb der Reihe (wieder eingeblendete Kacheln).</summary>
    public void Refresh() => Changed?.Invoke();

    public IEnumerable<HomeRowModel> Build()
    {
        var tiles = StreamingCatalog.Tiles(_context.Settings.Streaming).Select(ToModel).ToList();
        yield return new HomeRowModel(RowKey, "Streaming", tiles);
    }

    /// <summary>Womit und auf welchem Weg die Kachel startet, als Zeile unter dem Titel.</summary>
    public static string Describe(StreamingTile tile) =>
        tile.Launch == StreamingLaunch.BrowserTv ? "Browser · über VPN"
        : tile.UseVpn ? "Edge · über VPN"
        : "Edge · ohne VPN";

    private HomeTileModel ToModel(StreamingTile tile) => new()
    {
        Key = $"{RowKey}:{tile.Id}",
        Title = tile.Title,
        Meta = Describe(tile),
        BrandBrush = BrandBrush(tile.BrandColor),
        ImagePath = tile.ImagePath,
        Shape = TileShape.Landscape,
        Activate = () => _ = _launcher.LaunchAsync(tile),
        ShowOptions = () => _context.Navigator.ShowSheet(new StreamingOptionsSheet(_context, tile, Refresh)),
    };

    /// <summary>Die Farben stehen fest im Katalog; ein Test prüft, dass jede die Form „#RRGGBB“ hat.</summary>
    private static Brush BrandBrush(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)!);
        brush.Freeze();
        return brush;
    }
}
