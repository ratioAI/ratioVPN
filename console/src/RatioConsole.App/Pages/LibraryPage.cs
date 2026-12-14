using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using RatioConsole.App.Controls;
using RatioConsole.App.Services;
using RatioConsole.App.Shell;
using RatioConsole.App.Theme;
using RatioConsole.Core.Input;
using RatioConsole.Core.Library;

namespace RatioConsole.App.Pages;

/// <summary>
/// Alle Spiele als Raster mit Filter-Chips (Alle, Favoriten, je Quelle). L/R wechselt den Filter, X öffnet die
/// Optionen, A startet. Das Raster rollt so, dass über der gewählten Reihe eine Reihe Zusammenhang stehen bleibt.
/// </summary>
public sealed class LibraryPage : ConsolePage
{
    private const int Columns = 8;
    private const double SideMargin = 96;
    private const double ContentWidth = MainWindow.StageWidth - 2 * SideMargin;
    private const double TitleTop = 110;
    private const double CountTop = 130;
    private const double ChipsTop = 186;
    private const double ChipHeight = 52;
    private const double ChipFontSize = 20;
    private const double ChipPadding = 22;
    private const double ChipGap = 12;
    private const double GridTop = 272;
    private const double GridBottom = 980;
    private const double TileGap = 24;
    /// <summary>Rand um das Raster, damit die auf 106 % vergrößerte Kachel nicht am Ausschnitt abgeschnitten wird.</summary>
    private const double ScaleRoom = 20;
    private const double EmptyTop = 380;
    private const double EmptyGlyphSize = 96;
    private const double EmptyTextGap = 24;
    private const double EmptyButtonGap = 40;
    private static readonly Size TileSize = Tile.SizeOf(TileShape.Grid);
    private static readonly double RowPitch = TileSize.Height + TileGap;
    private static readonly Duration ScrollDuration = TimeSpan.FromMilliseconds(220);

    private static readonly IReadOnlyList<Hint> GridHints =
        [new(UiAction.Confirm, "Spielen"), new(UiAction.Options, "Optionen"), new(UiAction.PageRight, "Filter"), new(UiAction.Back, "Zurück")];
    private static readonly IReadOnlyList<Hint> ChipHints = [new(UiAction.Confirm, "OK"), new(UiAction.PageRight, "Filter"), new(UiAction.Back, "Zurück")];
    private static readonly IReadOnlyList<Hint> EmptyHints = [new(UiAction.Confirm, "Hinzufügen"), new(UiAction.Back, "Zurück")];

    private enum FocusArea
    {
        Grid,
        Chips,
        Empty,
    }

    /// <summary>Was Chips und Kacheln eines Spiels bestimmt, außer dem Cover; ein neuer Scan liefert neue Einträge.</summary>
    private readonly record struct TileState(GameEntry Game, bool IsFavorite, bool IsHidden, string? CustomCover);

    private readonly TextBlock _count = new();
    private readonly Canvas _chipsViewport = new() { Width = ContentWidth, Height = ChipHeight, ClipToBounds = true };
    private readonly StackPanel _chips = new() { Orientation = Orientation.Horizontal };
    private readonly TranslateTransform _chipsShift = new();
    private readonly Canvas _grid = new();
    private readonly TranslateTransform _gridShift = new();
    private readonly StackPanel _empty = new() { Width = MainWindow.StageWidth };
    private readonly Button _addButton = new();
    private readonly List<(Button Button, LibraryFilter Filter)> _chipButtons = [];
    private readonly List<(Tile Tile, GameEntry Game)> _tiles = [];
    private LibraryFilter _filter = LibraryFilter.All;
    private LibraryFilter? _shownFilter;
    private IReadOnlyList<TileState>? _shownStates;
    private FocusArea _focusArea = FocusArea.Grid;
    private string? _focusedGameId;
    private int _focusedIndex;
    private string? _ambientImage;
    private double _gridOffset;
    private int _isRebuildQueued;
    private bool _isStale;

    public LibraryPage(ConsoleContext context) : base(context)
    {
        var root = new Canvas();
        var title = new TextBlock { Text = "Bibliothek" };
        title.SetResourceReference(StyleProperty, "Text.H1");
        root.Place(title, SideMargin, TitleTop);
        _count.SetResourceReference(StyleProperty, "Text.Small");
        Canvas.SetRight(_count, SideMargin);
        Canvas.SetTop(_count, CountTop);
        root.Children.Add(_count);

        _chips.RenderTransform = _chipsShift;
        _chipsViewport.Children.Add(_chips);
        root.Place(_chipsViewport, SideMargin, ChipsTop);

        var gridViewport = new Canvas { Width = ContentWidth + 2 * ScaleRoom, Height = GridBottom - GridTop + 2 * ScaleRoom, ClipToBounds = true };
        _grid.RenderTransform = _gridShift;
        gridViewport.Place(_grid, ScaleRoom, ScaleRoom);
        root.Place(gridViewport, SideMargin - ScaleRoom, GridTop - ScaleRoom);

        BuildEmptyState();
        root.Place(_empty, 0, EmptyTop);
        Content = root;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        Rebuild();
    }

    public override IReadOnlyList<Hint> Hints => _focusArea switch
    {
        FocusArea.Grid => GridHints,
        FocusArea.Chips => ChipHints,
        _ => EmptyHints,
    };

    public override string? AmbientImage => _ambientImage;

    public override bool HandleAction(UiAction action)
    {
        switch (action)
        {
            case UiAction.PageLeft or UiAction.PageRight:
                return SwitchFilter(action == UiAction.PageRight ? 1 : -1);
            case UiAction.Options:
                return ShowOptions();
            case UiAction.Up or UiAction.Down or UiAction.Left or UiAction.Right:
                return Move(action);
            default:
                return base.HandleAction(action);
        }
    }

    /// <summary>Nach einem Neuaufbau dieselbe Kachel, sonst dieselbe Stelle im Raster, sonst Chip oder „Spiel hinzufügen“.</summary>
    protected override FrameworkElement? DefaultFocus()
    {
        if (_focusArea == FocusArea.Chips && SelectedChip() is { } chip) return chip;
        if (_tiles.Count == 0) return _addButton.Visibility == Visibility.Visible ? _addButton : SelectedChip();
        int index = _tiles.FindIndex(t => t.Game.Id == _focusedGameId);
        return _tiles[index >= 0 ? index : Math.Clamp(_focusedIndex, 0, _tiles.Count - 1)].Tile;
    }

    private void BuildEmptyState()
    {
        var icon = new TextBlock { Text = Icons.Library };
        icon.SetResourceReference(StyleProperty, "Text.Icon");
        icon.FontSize = EmptyGlyphSize;
        icon.SetResourceReference(TextBlock.ForegroundProperty, "TextFaintBrush");
        _empty.Children.Add(icon);
        var message = new TextBlock { Text = "Keine Spiele gefunden", Margin = new Thickness(0, EmptyTextGap, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
        message.SetResourceReference(StyleProperty, "Text.Row");
        _empty.Children.Add(message);

        _addButton.SetResourceReference(StyleProperty, "PillButton");
        _addButton.Content = ButtonContent.Create(Icons.Add, "Spiel hinzufügen");
        _addButton.Margin = new Thickness(0, EmptyButtonGap, 0, 0);
        _addButton.HorizontalAlignment = HorizontalAlignment.Center;
        _addButton.Visibility = Context.ShowAddGame is null ? Visibility.Collapsed : Visibility.Visible;
        _addButton.Click += (_, _) => Context.ShowAddGame?.Invoke();
        _addButton.GotKeyboardFocus += (_, _) => SetFocusArea(FocusArea.Empty);
        _empty.Children.Add(_addButton);
    }

    /// <summary>Weg von der Seite (Dateiauswahl, Zurück): nicht mehr auf die Bibliothek hören, sonst lebt die Seite ewig weiter.</summary>
    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Context.Library.Changed -= OnLibraryChanged;
        _isStale = true;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Context.Library.Changed -= OnLibraryChanged;
        Context.Library.Changed += OnLibraryChanged;
        if (!_isStale) return;
        _isStale = false;
        Rebuild();
    }

    /// <summary>Kann aus dem Scan-Thread kommen; mehrere Meldungen hintereinander ergeben einen Neuaufbau.</summary>
    private void OnLibraryChanged()
    {
        if (Interlocked.Exchange(ref _isRebuildQueued, 1) == 1) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            Interlocked.Exchange(ref _isRebuildQueued, 0);
            Rebuild();
        }));
    }

    /// <summary>
    /// Ändern sich nur Cover (die Suche meldet sich alle paar Sekunden), bekommen die vorhandenen Kacheln das neue Bild.
    /// Ein Neuaufbau ließe sonst jedes Cover kurz verschwinden und verschluckte einen Druck aufs Steuerkreuz.
    /// </summary>
    private void Rebuild()
    {
        var entries = Context.Library.Games.Select(game => (Game: game, Data: Context.Library.DataFor(game.Id))).ToList();
        var data = entries.ToDictionary(entry => entry.Game.Id, entry => entry.Data);
        var states = entries.Select(entry => new TileState(entry.Game, entry.Data.Favorite, entry.Data.Hidden, entry.Data.CustomCover)).ToList();
        if (_shownStates is not null && _shownFilter == _filter && states.SequenceEqual(_shownStates))
        {
            RefreshCovers(data);
            return;
        }
        _shownStates = states;

        var filters = LibraryFilter.AvailableFor(entries);
        if (!filters.Contains(_filter)) _filter = LibraryFilter.All;
        _shownFilter = _filter;

        BuildChips(entries.Count > 0 ? filters : []);
        var games = _filter.Apply(entries);
        BuildGrid(games, data);
        _count.Text = entries.Count == 0 ? "" : CountText(games.Count);
        _empty.Visibility = games.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_focusArea == FocusArea.Empty && games.Count > 0) _focusArea = FocusArea.Grid;

        // Ein offenes Blatt behält den Fokus; die Seite holt ihn erst zurück, wenn sie selbst vorn ist.
        if (!IsInFront) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => DefaultFocus()?.Focus()));
    }

    private static string CountText(int count) => count == 1 ? "1 Spiel" : $"{count} Spiele";

    private void BuildChips(IReadOnlyList<LibraryFilter> filters)
    {
        _chips.Children.Clear();
        _chipButtons.Clear();
        _chipsShift.X = 0;
        foreach (var filter in filters)
        {
            var chip = new Button
            {
                Content = filter.Label,
                Height = ChipHeight,
                FontSize = ChipFontSize,
                Padding = new Thickness(ChipPadding, 0, ChipPadding, 0),
                Margin = new Thickness(0, 0, ChipGap, 0),
            };
            chip.SetResourceReference(StyleProperty, "PillButton");
            if (filter == _filter) chip.SetResourceReference(BackgroundProperty, "AccentSoftBrush");
            chip.Click += (_, _) => SelectFilter(filter, shouldFocusChip: true);
            chip.GotKeyboardFocus += (_, _) => OnChipFocused(chip);
            _chipButtons.Add((chip, filter));
            _chips.Children.Add(chip);
        }
    }

    private void BuildGrid(IReadOnlyList<GameEntry> games, IReadOnlyDictionary<string, GameUserData> data)
    {
        _grid.Children.Clear();
        _tiles.Clear();
        for (int i = 0; i < games.Count; i++)
        {
            var game = games[i];
            var tile = CreateTile(game, data[game.Id]);
            Canvas.SetLeft(tile, i % Columns * (TileSize.Width + TileGap));
            Canvas.SetTop(tile, i / Columns * RowPitch);
            int index = i;
            tile.Click += (_, _) => _ = Context.Launcher.LaunchAsync(game);
            tile.GotKeyboardFocus += (_, _) => OnTileFocused(index);
            _tiles.Add((tile, game));
            _grid.Children.Add(tile);
        }
        int focusRow = Math.Max(0, _tiles.FindIndex(t => t.Game.Id == _focusedGameId)) / Columns;
        ScrollGridTo(focusRow, isInstant: true);
    }

    /// <summary>Form vor dem Bildpfad setzen: die Kachel wählt danach die Auflösung, in der sie das Bild lädt.</summary>
    private Tile CreateTile(GameEntry game, GameUserData data) => new()
    {
        Title = game.Title,
        Seed = game.Id,
        Shape = TileShape.Grid,
        ImagePath = CoverFor(game, data),
        Badge = data.Favorite ? Icons.Star : data.Hidden ? Icons.Hide : "",
    };

    private string? CoverFor(GameEntry game, GameUserData data) => data.CustomCover ?? Context.CoverPathFor(game) ?? game.CoverPath;

    /// <summary>Ein gleicher Pfad lädt nichts neu; nur Kacheln mit einem neu gefundenen Cover tauschen ihr Bild.</summary>
    private void RefreshCovers(IReadOnlyDictionary<string, GameUserData> data)
    {
        foreach (var (tile, game) in _tiles) tile.ImagePath = CoverFor(game, data[game.Id]);
        var focused = _tiles.FirstOrDefault(t => t.Tile.IsKeyboardFocused);
        if (focused.Tile is null || focused.Tile.ImagePath == _ambientImage) return;
        _ambientImage = focused.Tile.ImagePath;
        Context.Navigator.SetAmbient(_ambientImage, focused.Game.Id);
    }

    private void SetFocusArea(FocusArea area)
    {
        if (_focusArea == area) return;
        _focusArea = area;
        RaiseHintsChanged();
    }

    private void OnTileFocused(int index)
    {
        var (tile, game) = _tiles[index];
        _focusedIndex = index;
        _focusedGameId = game.Id;
        _ambientImage = tile.ImagePath;
        Context.Navigator.SetAmbient(_ambientImage, game.Id);
        ScrollGridTo(index / Columns, Context.ReduceMotion);
        SetFocusArea(FocusArea.Grid);
    }

    private void OnChipFocused(Button chip)
    {
        SetFocusArea(FocusArea.Chips);
        double left = chip.TranslatePoint(new Point(0, 0), _chips).X;
        double right = left + chip.ActualWidth;
        double offset = -_chipsShift.X;
        if (left < offset) offset = left;
        else if (right > offset + ContentWidth) offset = right - ContentWidth;
        _chipsShift.X = -offset;
    }

    /// <summary>Die Reihe über der gewählten bleibt sichtbar; am Ende rollt das Raster nicht weiter als nötig.</summary>
    private void ScrollGridTo(int row, bool isInstant)
    {
        int rows = (_tiles.Count + Columns - 1) / Columns;
        double maxOffset = Math.Max(0, rows * RowPitch - TileGap - (GridBottom - GridTop));
        double target = Math.Min(maxOffset, Math.Max(0, (row - 1) * RowPitch));
        if (isInstant)
        {
            _gridShift.BeginAnimation(TranslateTransform.YProperty, null);
            _gridShift.Y = -target;
        }
        else if (target != _gridOffset)
        {
            _gridShift.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(-target, ScrollDuration) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
        _gridOffset = target;
    }

    private Button? SelectedChip() => _chipButtons.FirstOrDefault(c => c.Filter == _filter).Button;

    private bool SwitchFilter(int step)
    {
        int current = _chipButtons.FindIndex(c => c.Filter == _filter);
        int next = current + step;
        if (current < 0 || next < 0 || next >= _chipButtons.Count) return false;
        SelectFilter(_chipButtons[next].Filter, shouldFocusChip: _focusArea == FocusArea.Chips);
        return true;
    }

    private void SelectFilter(LibraryFilter filter, bool shouldFocusChip)
    {
        _filter = filter;
        _focusedGameId = null;
        _focusedIndex = 0;
        _focusArea = shouldFocusChip ? FocusArea.Chips : FocusArea.Grid;
        Rebuild();
        RaiseHintsChanged();
    }

    private bool ShowOptions()
    {
        int index = _tiles.FindIndex(t => t.Tile.IsKeyboardFocused);
        if (index < 0 || Context.ShowGameOptions is not { } show) return false;
        show(_tiles[index].Game);
        return true;
    }

    private bool Move(UiAction direction)
    {
        var focused = Keyboard.FocusedElement;
        int tileIndex = _tiles.FindIndex(t => t.Tile == focused);
        if (tileIndex >= 0) return MoveInGrid(tileIndex, direction);
        int chipIndex = _chipButtons.FindIndex(c => c.Button == focused);
        if (chipIndex >= 0) return MoveFromChip(chipIndex, direction);
        if (focused == _addButton) return direction == UiAction.Up && (SelectedChip()?.Focus() ?? false);
        return DefaultFocus()?.Focus() ?? false;
    }

    /// <summary>Feste Spalten statt räumlicher Suche: das Raster rollt beim Bewegen, und Kachelpositionen sind mitten in der Animation.</summary>
    private bool MoveInGrid(int index, UiAction direction)
    {
        int column = index % Columns;
        int target = direction switch
        {
            UiAction.Left when column > 0 => index - 1,
            UiAction.Right when column < Columns - 1 => index + 1,
            UiAction.Up => index - Columns,
            UiAction.Down => IndexBelow(index),
            _ => -1,
        };
        if (direction == UiAction.Up && target < 0) return SelectedChip()?.Focus() ?? false;
        return target >= 0 && target < _tiles.Count && _tiles[target].Tile.Focus();
    }

    /// <summary>Unter einer Kachel ohne Nachbarn in der letzten, kürzeren Reihe geht es zur letzten Kachel.</summary>
    private int IndexBelow(int index)
    {
        int below = index + Columns;
        if (below < _tiles.Count) return below;
        int lastRowStart = (_tiles.Count - 1) / Columns * Columns;
        return index < lastRowStart ? _tiles.Count - 1 : -1;
    }

    private bool MoveFromChip(int chipIndex, UiAction direction)
    {
        int target = direction switch
        {
            UiAction.Left => chipIndex - 1,
            UiAction.Right => chipIndex + 1,
            _ => -1,
        };
        if (target >= 0 && target < _chipButtons.Count) return _chipButtons[target].Button.Focus();
        if (direction != UiAction.Down) return false;
        if (_tiles.Count == 0) return _addButton.Visibility == Visibility.Visible && _addButton.Focus();
        // Zurück in die oberste Reihe an die Stelle, von der man gekommen ist.
        int index = _focusedIndex < Columns ? _focusedIndex : 0;
        return _tiles[Math.Min(index, _tiles.Count - 1)].Tile.Focus();
    }
}
