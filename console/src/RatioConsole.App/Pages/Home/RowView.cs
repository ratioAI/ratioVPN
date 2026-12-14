using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using RatioConsole.App.Controls;
using RatioConsole.App.Services;

namespace RatioConsole.App.Pages.Home;

/// <summary>
/// Eine Reihe des Startbildschirms: Titel und Kacheln nebeneinander. Die Reihe rollt erst, wenn der Fokus
/// über die vierte sichtbare Kachel hinausgeht, damit links immer etwas Kontext stehen bleibt.
/// </summary>
internal sealed class RowView : StackPanel
{
    public const double TileGap = 24;
    public const int FreeSlots = 3;
    public const double VisibleWidth = 1920 - 2 * 96;
    private static readonly Duration ScrollDuration = TimeSpan.FromMilliseconds(220);

    private readonly StackPanel _tilesPanel = new() { Orientation = Orientation.Horizontal };
    private readonly TranslateTransform _shift = new();
    private readonly TextBlock _title;

    public RowView(HomeRowModel model, Action<RowView, Tile, HomeTileModel> onFocused)
    {
        Model = model;
        _title = new TextBlock { Text = model.Title, Margin = new Thickness(0, 0, 0, 18) };
        _title.SetResourceReference(StyleProperty, "Text.Row");
        Children.Add(_title);
        _tilesPanel.RenderTransform = _shift;
        Children.Add(_tilesPanel);

        foreach (var tileModel in model.Tiles)
        {
            var tile = CreateTile(tileModel);
            tile.Margin = new Thickness(0, 0, TileGap, 0);
            tile.Click += (_, _) => tileModel.Activate();
            tile.GotKeyboardFocus += (_, _) => onFocused(this, tile, tileModel);
            Tiles.Add((tile, tileModel));
            _tilesPanel.Children.Add(tile);
        }
    }

    public HomeRowModel Model { get; }
    public List<(Tile Tile, HomeTileModel Model)> Tiles { get; } = [];

    public double TileHeight => Tiles.Count > 0 ? Tile.SizeOf(Tiles[0].Model.Shape).Height : 0;

    public void SetActive(bool active, bool instant)
    {
        double opacity = active ? 1 : 0.55;
        if (instant) Opacity = opacity;
        else BeginAnimation(OpacityProperty, new DoubleAnimation(opacity, ScrollDuration));
    }

    /// <summary>Rollt so, dass die Kachel sichtbar ist; am Ende der Reihe nicht weiter als nötig.</summary>
    public void ScrollTo(int index, bool instant)
    {
        if (Tiles.Count == 0) return;
        double step = Tile.SizeOf(Tiles[0].Model.Shape).Width + TileGap;
        double total = Tiles.Count * step - TileGap;
        double maxScroll = Math.Max(0, total - VisibleWidth);
        double target = -Math.Min(maxScroll, Math.Max(0, (index - FreeSlots) * step));
        if (instant)
        {
            _shift.BeginAnimation(TranslateTransform.XProperty, null);
            _shift.X = target;
            return;
        }
        _shift.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(target, ScrollDuration) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private static Tile CreateTile(HomeTileModel model) => new()
    {
        Title = model.Title,
        Seed = model.Key,
        Shape = model.Shape,
        Glyph = model.Glyph ?? "",
        BrandBrush = model.BrandBrush,
        ImagePath = model.ImagePath,
        Badge = model.Badge ?? "",
    };
}
