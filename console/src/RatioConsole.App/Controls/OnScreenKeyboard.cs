using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using RatioConsole.App.Services;
using RatioConsole.App.Shell;
using RatioConsole.App.Theme;
using RatioConsole.Core.Input;
using RatioConsole.Core.Keyboard;

namespace RatioConsole.App.Controls;

/// <summary>
/// Bildschirmtastatur, unten angedockt: oben die Eingabezeile, darunter QWERTZ in drei Ebenen. Die gewählte Taste
/// ist mit der Akzentfarbe gefüllt, weil Klammern in dem dichten Raster unruhig wirken. Getippter Text geht an
/// <see cref="Target"/> und zugleich in die eigene Eingabezeile.
/// </summary>
public sealed class OnScreenKeyboard : UserControl, IActionHandler, ITextTarget
{
    public const double DesignHeight = 420;
    public const double SurfaceRadius = 22;
    public const double TopPadding = 20;
    public const double InputHeight = 52;
    public const double InputGap = 16;
    public const double KeyHeight = 52;
    public const double RowGap = 10;
    public const double KeyRadius = 12;
    public const double InputPadding = 24;
    public const double InputBorder = 1;
    public const double CaretWidth = 3;
    public const double CaretHeight = 30;
    public const double HintColumnMargin = 96;
    public const double HintTextGap = 12;
    public const double CharFontSize = 26;
    public const double LabelFontSize = 20;
    public const double IconFontSize = 24;
    /// <summary>Leuchtende Unterkante der Umschalttaste bei festgestellter Großschreibung.</summary>
    public const double CapsLockBar = 4;
    public static readonly double KeysWidth = KeyboardLayout.PixelWidth(KeyboardLayout.WidthUnits);

    private readonly KeyboardGrid _grid = new();
    private readonly Border _surface = new() { CornerRadius = new CornerRadius(SurfaceRadius, SurfaceRadius, 0, 0) };
    private readonly Canvas _keysCanvas = new() { Width = KeysWidth };
    private readonly Canvas _lineViewport = new() { ClipToBounds = true, Height = InputHeight - 2 * InputBorder };
    private readonly StackPanel _line = new() { Orientation = Orientation.Horizontal, Height = InputHeight - 2 * InputBorder };
    private readonly TextBlock _beforeCaret = LineText();
    private readonly TextBlock _afterCaret = LineText();
    private readonly StackPanel _hintColumn = new()
    {
        HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(0, 0, HintColumnMargin, 0),
        Visibility = Visibility.Collapsed,
    };
    private Border[][] _keys = [];
    private KeyboardLayer _shownLayer;
    private TextEdit _edit = new();
    private string _initialText = "";
    private bool _isPassword;
    private bool _showSurface = true;

    public OnScreenKeyboard()
    {
        Height = DesignHeight;
        Focusable = false;
        _surface.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");

        var column = new StackPanel { Width = KeysWidth, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, TopPadding, 0, 0) };
        column.Children.Add(BuildInputLine());
        _keysCanvas.Height = Rows * KeyHeight + (Rows - 1) * RowGap;
        _keysCanvas.Margin = new Thickness(0, InputGap, 0, 0);
        column.Children.Add(_keysCanvas);

        var root = new Grid();
        root.Children.Add(column);
        root.Children.Add(_hintColumn);
        _surface.Child = root;
        Content = _surface;

        BuildKeys();
        Loaded += (_, _) => RenderLine();
    }

    /// <summary>Empfänger der Eingaben (Browserfeld, Vordergrundfenster); null = nur die eigene Eingabezeile.</summary>
    public ITextTarget? Target { get; set; }

    /// <summary>Setzt Eingabezeile und Ebene zurück und beginnt mit diesem Text.</summary>
    public string InitialText
    {
        get => _initialText;
        set
        {
            _initialText = value;
            _edit = new TextEdit(value);
            _grid.Reset();
            BuildKeys();
            RenderLine();
        }
    }

    /// <summary>Zeigt Punkte statt Zeichen in der Eingabezeile.</summary>
    public bool IsPassword
    {
        get => _isPassword;
        set
        {
            _isPassword = value;
            RenderLine();
        }
    }

    /// <summary>Eigene Fläche mit runden Ecken; aus, wenn die Tastatur in einem Blatt liegt, das schon eine hat.</summary>
    public bool ShowSurface
    {
        get => _showSurface;
        set
        {
            _showSurface = value;
            if (value) _surface.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            else _surface.Background = null;
        }
    }

    public string Text => _edit.Text;

    /// <summary>B: Tastatur schließen, ohne Enter zu senden.</summary>
    public event Action? Closed;

    /// <summary>↵ oder +: Enter wurde an das Ziel geschickt, die Eingabe ist fertig.</summary>
    public event Action? Submitted;

    public IReadOnlyList<Hint> Hints { get; } =
    [
        new(UiAction.Confirm, "Taste"),
        new(UiAction.Options, "⌫"),
        new(UiAction.Search, "Leer"),
        new(UiAction.Menu, "Fertig"),
        new(UiAction.Back, "Schließen"),
    ];

    /// <summary>Die Hinweise der Tastatur ändern sich nie.</summary>
    public event Action? HintsChanged
    {
        add { }
        remove { }
    }

    private static int Rows => KeyboardLayout.Rows(KeyboardLayer.Letters).Count;

    public bool HandleAction(UiAction action)
    {
        if (action.IsDirection()) return MoveSelection(action);
        switch (action)
        {
            case UiAction.Confirm:
                return Apply(_grid.Press());
            case UiAction.Options:
                SendKey(TextKey.Backspace);
                return true;
            case UiAction.Search:
                InsertText(" ");
                return true;
            case UiAction.Menu:
                SendKey(TextKey.Enter);
                return true;
            case UiAction.TriggerLeft:
                return Apply(_grid.ToggleShift());
            case UiAction.Info:
                return Apply(_grid.ToggleSymbols());
            case UiAction.PageLeft or UiAction.PageRight:
                SendKey(action == UiAction.PageLeft ? TextKey.Left : TextKey.Right);
                return true;
            case UiAction.Back:
                Closed?.Invoke();
                return true;
            default:
                return false;
        }
    }

    public void InsertText(string text)
    {
        _edit.Insert(text);
        Target?.InsertText(text);
        RenderLine();
    }

    /// <summary>Cursor und Löschen wirken auf beide Seiten, auch wenn die eigene Zeile am Rand steht: das Ziel kann mehr Text haben.</summary>
    public void SendKey(TextKey key)
    {
        _edit.Apply(key);
        Target?.SendKey(key);
        RenderLine();
        if (key == TextKey.Enter) Submitted?.Invoke();
    }

    /// <summary>Tastenhinweise rechts neben den Tasten, für das Fenster über Spielen ohne eigene Hinweisleiste.</summary>
    public void ShowHintColumn(ButtonLayout layout, PadFamily family)
    {
        _hintColumn.Children.Clear();
        foreach (var hint in Hints)
        {
            if (ButtonMap.ToButton(hint.Action, layout) is not { } button) continue;
            var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, RowGap) };
            item.Children.Add(new ButtonGlyph { Label = ButtonMap.LabelFor(button, family) });
            var text = new TextBlock { Text = hint.Text, Margin = new Thickness(HintTextGap, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            text.SetResourceReference(StyleProperty, "Text.Label");
            text.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
            item.Children.Add(text);
            _hintColumn.Children.Add(item);
        }
        _hintColumn.Visibility = Visibility.Visible;
    }

    private bool MoveSelection(UiAction direction)
    {
        int row = _grid.Row, index = _grid.Index;
        if (!_grid.Move(direction)) return false;
        Paint(row, index);
        Paint(_grid.Row, _grid.Index);
        return true;
    }

    private bool Apply(KeyPress press)
    {
        if (press.IsNone) return false;
        if (press.Text is { } text) InsertText(text);
        else if (press.Key is { } key) SendKey(key);
        if (_grid.Layer != _shownLayer) BuildKeys();
        else PaintAll();
        return true;
    }

    private Border BuildInputLine()
    {
        var caret = new Rectangle { Width = CaretWidth, Height = CaretHeight, Margin = new Thickness(1, 0, 1, 0), VerticalAlignment = VerticalAlignment.Center };
        caret.SetResourceReference(Shape.FillProperty, "AccentBrush");
        _line.Children.Add(_beforeCaret);
        _line.Children.Add(caret);
        _line.Children.Add(_afterCaret);
        _lineViewport.Children.Add(_line);

        var field = new Border
        {
            Height = InputHeight,
            CornerRadius = new CornerRadius(InputHeight / 2),
            BorderThickness = new Thickness(InputBorder),
            Padding = new Thickness(InputPadding, 0, InputPadding, 0),
            Child = _lineViewport,
        };
        field.SetResourceReference(Border.BackgroundProperty, "InkBrush");
        field.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        return field;
    }

    private static TextBlock LineText()
    {
        var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.None };
        text.SetResourceReference(StyleProperty, "Text.Body");
        return text;
    }

    /// <summary>Langer Text rollt nach links, damit der Cursor immer sichtbar bleibt.</summary>
    private void RenderLine()
    {
        _beforeCaret.Text = _isPassword ? TextEdit.Mask(_edit.BeforeCaret) : _edit.BeforeCaret;
        _afterCaret.Text = _isPassword ? TextEdit.Mask(_edit.AfterCaret) : _edit.AfterCaret;
        _beforeCaret.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double visible = KeysWidth - 2 * InputPadding - 2 * CaretWidth;
        Canvas.SetLeft(_line, -Math.Max(0, _beforeCaret.DesiredSize.Width - visible));
    }

    private void BuildKeys()
    {
        _keysCanvas.Children.Clear();
        var rows = _grid.Rows;
        _keys = new Border[rows.Count][];
        for (int r = 0; r < rows.Count; r++)
        {
            _keys[r] = new Border[rows[r].Count];
            for (int i = 0; i < rows[r].Count; i++)
            {
                var key = BuildKey(rows[r][i].Key);
                Canvas.SetLeft(key, KeyboardLayout.PixelLeft(rows[r][i].Left));
                Canvas.SetTop(key, r * (KeyHeight + RowGap));
                _keysCanvas.Children.Add(key);
                _keys[r][i] = key;
            }
        }
        _shownLayer = _grid.Layer;
        PaintAll();
    }

    private static Border BuildKey(KeyDef key)
    {
        var label = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        string? glyph = key.Kind switch
        {
            KeyKind.Shift => Icons.KeyShift,
            KeyKind.Backspace => Icons.KeyBackspace,
            KeyKind.Enter => Icons.KeyEnter,
            _ => null,
        };
        if (glyph is not null)
        {
            label.Text = glyph;
            label.SetResourceReference(StyleProperty, "Text.Icon");
            label.FontSize = IconFontSize;
        }
        else
        {
            label.Text = key.Label;
            label.SetResourceReference(StyleProperty, "Text.Label");
            label.FontSize = key.Kind == KeyKind.Char ? CharFontSize : LabelFontSize;
        }
        return new Border
        {
            Width = KeyboardLayout.PixelWidth(key.Width),
            Height = KeyHeight,
            CornerRadius = new CornerRadius(KeyRadius),
            Child = label,
        };
    }

    private void PaintAll()
    {
        for (int r = 0; r < _keys.Length; r++)
        {
            for (int i = 0; i < _keys[r].Length; i++) Paint(r, i);
        }
    }

    /// <summary>Gewählt = Akzentfläche; aktives Umschalten leicht getönt, festgestellt mit Unterstrich.</summary>
    private void Paint(int row, int index)
    {
        var view = _keys[row][index];
        var key = _grid.Rows[row][index].Key;
        bool isSelected = row == _grid.Row && index == _grid.Index;
        bool isShiftActive = key.Kind == KeyKind.Shift && _grid.Layer == KeyboardLayer.Shifted;
        view.SetResourceReference(Border.BackgroundProperty, BackgroundOf(key, isSelected, isShiftActive));
        view.BorderThickness = new Thickness(0, 0, 0, isShiftActive && _grid.IsCapsLock ? CapsLockBar : 0);
        view.SetResourceReference(Border.BorderBrushProperty, isSelected ? "InkBrush" : "AccentBrush");
        ((TextBlock)view.Child).SetResourceReference(TextBlock.ForegroundProperty, isSelected ? "InkBrush" : "TextBrush");
    }

    private static string BackgroundOf(KeyDef key, bool isSelected, bool isShiftActive)
    {
        if (isSelected) return "AccentBrush";
        if (isShiftActive) return "AccentSoftBrush";
        bool isSpecial = key.Kind is KeyKind.Shift or KeyKind.Symbols or KeyKind.Backspace or KeyKind.Enter;
        return isSpecial ? "LineBrush" : "SurfaceHighBrush";
    }
}
