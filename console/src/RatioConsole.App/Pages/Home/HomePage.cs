using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using RatioConsole.App.Controls;
using RatioConsole.App.Services;
using RatioConsole.App.Shell;
using RatioConsole.Core.Input;

namespace RatioConsole.App.Pages.Home;

/// <summary>
/// Startbildschirm: oben die Hauptfläche mit Titel und Metadaten der gewählten Kachel, darunter Reihen.
/// Die aktive Reihe rastet immer auf derselben Höhe ein; X öffnet Optionen, Y die Suche, + das Ein/Aus-Menü.
/// </summary>
public sealed class HomePage : ConsolePage
{
    public const double SideMargin = 96;
    public const double HeroTop = 190;
    /// <summary>Oberkante der aktiven Reihe; darüber bleibt Platz für die Vergrößerung der fokussierten Kachel.</summary>
    public const double RowsTop = 548;
    public const double RowsBottom = 1000;
    public const double RowGap = 44;
    private const double ScaleRoom = 24;
    private static readonly Duration ScrollDuration = TimeSpan.FromMilliseconds(240);

    private readonly TextBlock _heroTitle = new();
    private readonly TextBlock _heroMeta = new();
    private readonly StackPanel _rowsPanel = new();
    private readonly TranslateTransform _rowsShift = new();
    private readonly List<RowView> _rows = [];
    private HomeTileModel? _focusedModel;
    private string? _focusedRowKey;
    private int _focusedIndex;
    private RowView? _activeRow;
    private bool _rebuildPending;

    public HomePage(ConsoleContext context) : base(context)
    {
        var root = new Canvas();
        _heroTitle.SetResourceReference(StyleProperty, "Text.Hero");
        _heroTitle.MaxWidth = 1200;
        _heroMeta.SetResourceReference(StyleProperty, "Text.Body");
        _heroMeta.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        var hero = new StackPanel();
        hero.Children.Add(_heroTitle);
        _heroMeta.Margin = new Thickness(4, 10, 0, 0);
        hero.Children.Add(_heroMeta);
        Canvas.SetLeft(hero, SideMargin);
        Canvas.SetTop(hero, HeroTop);
        root.Children.Add(hero);

        var viewport = new Canvas { Width = 1920, Height = RowsBottom - RowsTop + ScaleRoom, ClipToBounds = true };
        Canvas.SetTop(viewport, RowsTop - ScaleRoom);
        _rowsPanel.RenderTransform = _rowsShift;
        _rowsPanel.Margin = new Thickness(SideMargin, ScaleRoom, 0, 0);
        viewport.Children.Add(_rowsPanel);
        root.Children.Add(viewport);
        Content = root;

        foreach (var source in context.HomeRows) source.Changed += ScheduleRebuild;
        Rebuild();
    }

    public override IReadOnlyList<Hint> Hints
    {
        get
        {
            var hints = new List<Hint> { new(UiAction.Confirm, _focusedModel?.ActionText ?? "Öffnen") };
            if (_focusedModel?.ShowOptions is not null) hints.Add(new Hint(UiAction.Options, "Optionen"));
            hints.Add(new Hint(UiAction.Search, "Suchen"));
            hints.Add(new Hint(UiAction.Menu, "Ein/Aus"));
            return hints;
        }
    }

    public override bool HandleAction(UiAction action)
    {
        switch (action)
        {
            case UiAction.Options when _focusedModel?.ShowOptions is { } showOptions:
                showOptions();
                return true;
            case UiAction.Search:
                Context.Browser.Open();
                return true;
            case UiAction.Menu:
                Context.ShowPowerMenu();
                return true;
            case UiAction.PageLeft or UiAction.PageRight:
                return JumpWithinRow(action == UiAction.PageRight);
            case UiAction.Back:
                return FocusFirstTileOfActiveRow();
            default:
                return base.HandleAction(action);
        }
    }

    protected override FrameworkElement? DefaultFocus() => LastFocusedTile() ?? _rows.FirstOrDefault()?.Tiles.FirstOrDefault().Tile;

    /// <summary>Die zuletzt gewählte Kachel nach einem Neuaufbau; ist sie weg (ausgeblendet), die an ihrer Stelle in der Reihe.</summary>
    private Tile? LastFocusedTile()
    {
        if (_focusedModel is null) return null;
        var same = _rows.SelectMany(r => r.Tiles).FirstOrDefault(t => t.Model.Key == _focusedModel.Key).Tile;
        if (same is not null) return same;
        var row = _rows.FirstOrDefault(r => r.Model.Key == _focusedRowKey);
        return row is null ? null : row.Tiles[Math.Min(_focusedIndex, row.Tiles.Count - 1)].Tile;
    }

    private void ScheduleRebuild()
    {
        if (_rebuildPending) return;
        _rebuildPending = true;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _rebuildPending = false;
            Rebuild();
        }));
    }

    private void Rebuild()
    {
        _rows.Clear();
        _rowsPanel.Children.Clear();
        foreach (var source in Context.HomeRows.OrderBy(s => s.Order))
        {
            foreach (var model in source.Build().Where(r => r.Tiles.Count > 0))
            {
                var row = new RowView(model, OnTileFocused) { Margin = new Thickness(0, 0, 0, RowGap) };
                row.SetActive(false, instant: true);
                _rows.Add(row);
                _rowsPanel.Children.Add(row);
            }
        }
        // Unter einem Blatt bleibt der Fokus im Blatt; OnShown holt die Kachel zurück, sobald es zu ist.
        if (_focusedModel is null || !IsLoaded || Context.Navigator.CurrentSheet is not null) return;
        Dispatcher.BeginInvoke(new Action(() => DefaultFocus()?.Focus()), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void OnTileFocused(RowView row, Tile tile, HomeTileModel model)
    {
        bool hintsChange = _focusedModel?.ShowOptions is null != model.ShowOptions is null || _focusedModel?.ActionText != model.ActionText;
        int index = row.Tiles.FindIndex(t => t.Tile == tile);
        _focusedModel = model;
        _focusedRowKey = row.Model.Key;
        _focusedIndex = index;
        _heroTitle.Text = model.Title;
        _heroMeta.Text = model.Meta ?? "";
        Context.Navigator.SetAmbient(model.ImagePath, model.Key);

        bool instant = Context.ReduceMotion;
        if (_activeRow != row)
        {
            _activeRow?.SetActive(false, instant);
            row.SetActive(true, instant);
            _activeRow = row;
            ScrollRowsTo(row, instant);
        }
        row.ScrollTo(index, instant);
        if (hintsChange) RaiseHintsChanged();
    }

    private void ScrollRowsTo(RowView row, bool instant)
    {
        double offset = 0;
        foreach (var r in _rows)
        {
            if (r == row) break;
            offset += r.ActualHeight + RowGap;
        }
        if (instant)
        {
            _rowsShift.BeginAnimation(TranslateTransform.YProperty, null);
            _rowsShift.Y = -offset;
            return;
        }
        _rowsShift.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(-offset, ScrollDuration) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    /// <summary>L/R springt eine Bildschirmbreite weiter, für lange Bibliotheksreihen.</summary>
    private bool JumpWithinRow(bool forward)
    {
        if (_activeRow is null || Keyboard.FocusedElement is not Tile current) return false;
        int index = _activeRow.Tiles.FindIndex(t => t.Tile == current);
        if (index < 0) return false;
        int target = Math.Clamp(index + (forward ? 6 : -6), 0, _activeRow.Tiles.Count - 1);
        return target != index && _activeRow.Tiles[target].Tile.Focus();
    }

    /// <summary>B auf dem Startbildschirm springt an den Anfang der Reihe, wie man es von Konsolen kennt.</summary>
    private bool FocusFirstTileOfActiveRow()
    {
        if (_activeRow is null || _activeRow.Tiles.Count == 0) return false;
        var first = _activeRow.Tiles[0].Tile;
        return !first.IsKeyboardFocused && first.Focus();
    }
}
