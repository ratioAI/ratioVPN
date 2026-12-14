using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using RatioConsole.App.Controls;
using RatioConsole.App.Theme;
using RatioConsole.Core.Settings;

namespace RatioConsole.App.Browser;

/// <summary>Startansicht eines leeren Tabs: große Suchpille und darunter die Schnellkacheln aus den Einstellungen.</summary>
internal sealed class BrowserStartView : StackPanel
{
    public const double SearchWidth = 1040;
    public const double SearchHeight = 96;
    public const double SearchFontSize = 28;
    public const double TilesTop = 64;
    public const double TileGap = 24;
    public const double MaxRowWidth = 1728;

    private readonly WrapPanel _tiles = new() { HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = MaxRowWidth + TileGap };

    public BrowserStartView()
    {
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        var caption = ButtonContent.Caption(BrowserToolbar.AddressPlaceholder, "Text.Body");
        caption.FontSize = SearchFontSize;
        caption.Opacity = BrowserToolbar.PlaceholderOpacity;
        SearchButton = ButtonContent.Pill(ButtonContent.Row(ButtonContent.Glyph(Icons.Search, SearchFontSize), caption), () => SearchRequested?.Invoke());
        SearchButton.Width = SearchWidth;
        SearchButton.Height = SearchHeight;
        SearchButton.HorizontalAlignment = HorizontalAlignment.Center;
        Children.Add(SearchButton);
        _tiles.Margin = new Thickness(0, TilesTop, 0, 0);
        Children.Add(_tiles);
    }

    public event Action? SearchRequested;

    /// <summary>Adresse der gewählten Schnellkachel.</summary>
    public event Action<string>? QuickTileRequested;

    public Button SearchButton { get; }

    /// <summary>Die Kacheln sind in den Einstellungen änderbar, deshalb wird bei jedem Anzeigen neu gebaut.</summary>
    public void ShowTiles(IReadOnlyList<QuickTile> tiles)
    {
        _tiles.Children.Clear();
        foreach (var quick in tiles)
        {
            string url = quick.Url;
            var tile = new Tile { Shape = TileShape.Wide, Title = quick.Title, Seed = "web:" + url, Margin = new Thickness(0, 0, TileGap, TileGap) };
            tile.Click += (_, _) => QuickTileRequested?.Invoke(url);
            _tiles.Children.Add(tile);
        }
    }
}
