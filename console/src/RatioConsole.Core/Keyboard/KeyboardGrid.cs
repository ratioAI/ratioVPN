using RatioConsole.Core.Input;

namespace RatioConsole.Core.Keyboard;

/// <summary>Ergebnis eines Tastendrucks: Text einfügen, eine Sondertaste senden oder nur die Ebene wechseln.</summary>
public readonly record struct KeyPress(string? Text, TextKey? Key, bool ChangedLayer)
{
    public static KeyPress None => default;
    public static KeyPress LayerChange => new(null, null, true);

    public bool IsNone => Text is null && Key is null && !ChangedLayer;

    public static KeyPress Insert(string text) => new(text, null, false);
    public static KeyPress Send(TextKey key) => new(null, key, false);
}

/// <summary>
/// Auswahl auf der Bildschirmtastatur. Links/rechts bleibt in der Reihe, hoch/runter nimmt die Taste, deren Mitte
/// am nächsten liegt. Umschalten gilt für ein Zeichen; zweimal Umschalten hält die Großschreibung.
/// </summary>
public sealed class KeyboardGrid
{
    public const int StartRow = 1;
    private const double TieTolerance = 1e-9;

    /// <summary>Waagerechte Lage der letzten Seitwärtsbewegung; entscheidet Gleichstände beim Wechsel der Reihe.</summary>
    private double _anchor;

    public KeyboardGrid() => Reset();

    public KeyboardLayer Layer { get; private set; }
    public bool IsCapsLock { get; private set; }
    public int Row { get; private set; }
    public int Index { get; private set; }

    public IReadOnlyList<IReadOnlyList<KeySlot>> Rows => KeyboardLayout.Rows(Layer);
    public KeyDef Current => Rows[Row][Index].Key;

    /// <summary>Buchstaben, Auswahl auf dem ersten Buchstaben.</summary>
    public void Reset()
    {
        Layer = KeyboardLayer.Letters;
        IsCapsLock = false;
        Row = StartRow;
        Index = 0;
        _anchor = Rows[Row][Index].Center;
    }

    /// <returns>false am Rand; die Auswahl springt nie auf die andere Seite.</returns>
    public bool Move(UiAction direction)
    {
        switch (direction)
        {
            case UiAction.Left when Index > 0:
                Index--;
                break;
            case UiAction.Right when Index < Rows[Row].Count - 1:
                Index++;
                break;
            case UiAction.Up when Row > 0:
                ChangeRow(Row - 1);
                return true;
            case UiAction.Down when Row < Rows.Count - 1:
                ChangeRow(Row + 1);
                return true;
            default:
                return false;
        }
        _anchor = Rows[Row][Index].Center;
        return true;
    }

    public KeyPress Press()
    {
        var key = Current;
        switch (key.Kind)
        {
            case KeyKind.Shift:
                return ToggleShift();
            case KeyKind.Symbols:
                return ToggleSymbols();
            case KeyKind.Backspace:
                return KeyPress.Send(TextKey.Backspace);
            case KeyKind.Enter:
                return KeyPress.Send(TextKey.Enter);
            case KeyKind.Char or KeyKind.Text:
                if (Layer == KeyboardLayer.Shifted && !IsCapsLock) Layer = KeyboardLayer.Letters;
                return KeyPress.Insert(key.Label);
            default:
                return KeyPress.Insert(key.Output ?? "");
        }
    }

    /// <summary>Buchstaben → einmal groß → feststellen → Buchstaben. In „?123“ ohne Wirkung.</summary>
    public KeyPress ToggleShift()
    {
        switch (Layer)
        {
            case KeyboardLayer.Letters:
                Layer = KeyboardLayer.Shifted;
                return KeyPress.LayerChange;
            case KeyboardLayer.Shifted when !IsCapsLock:
                IsCapsLock = true;
                return KeyPress.LayerChange;
            case KeyboardLayer.Shifted:
                IsCapsLock = false;
                Layer = KeyboardLayer.Letters;
                return KeyPress.LayerChange;
            default:
                return KeyPress.None;
        }
    }

    public KeyPress ToggleSymbols()
    {
        Layer = Layer == KeyboardLayer.Symbols ? KeyboardLayer.Letters : KeyboardLayer.Symbols;
        IsCapsLock = false;
        return KeyPress.LayerChange;
    }

    private void ChangeRow(int target)
    {
        double from = Rows[Row][Index].Center;
        var candidates = Rows[target];
        int best = 0;
        for (int i = 1; i < candidates.Count; i++)
        {
            if (IsCloser(candidates[i].Center, candidates[best].Center, from)) best = i;
        }
        Row = target;
        Index = best;
    }

    /// <summary>Gleich weit entfernt entscheidet die gemerkte Spalte, danach gewinnt die linke Taste.</summary>
    private bool IsCloser(double candidate, double best, double from)
    {
        double difference = Math.Abs(candidate - from) - Math.Abs(best - from);
        if (Math.Abs(difference) > TieTolerance) return difference < 0;
        return Math.Abs(candidate - _anchor) < Math.Abs(best - _anchor) - TieTolerance;
    }
}
