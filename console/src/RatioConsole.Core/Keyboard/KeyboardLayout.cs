namespace RatioConsole.Core.Keyboard;

public enum KeyboardLayer
{
    Letters,
    /// <summary>Großbuchstaben und die Zeichen über den Ziffern, wie bei einer deutschen Tastatur.</summary>
    Shifted,
    Symbols,
}

public enum KeyKind
{
    /// <summary>Ein einzelnes Zeichen.</summary>
    Char,
    /// <summary>Mehrere Zeichen auf einmal, z. B. „.de“.</summary>
    Text,
    Shift,
    /// <summary>Wechselt zwischen Buchstaben und der Ebene „?123“.</summary>
    Symbols,
    Space,
    Backspace,
    Enter,
}

/// <summary>Eine Taste; die Breite zählt in Tasteneinheiten (1 = eine Buchstabentaste).</summary>
public sealed record KeyDef(KeyKind Kind, string Label, double Width = 1)
{
    /// <summary>Text, den die Taste einfügt; null bei Sondertasten.</summary>
    public string? Output => Kind switch
    {
        KeyKind.Char or KeyKind.Text => Label,
        KeyKind.Space => " ",
        _ => null,
    };
}

/// <summary>Taste mit ihrer linken Kante in Tasteneinheiten; kürzere Reihen sind schon mittig eingerückt.</summary>
public sealed record KeySlot(KeyDef Key, double Left)
{
    public double Center => Left + Key.Width / 2;
}

/// <summary>
/// Deutsche QWERTZ-Belegung der Bildschirmtastatur in drei Ebenen. Alle Ebenen haben dieselbe Geometrie,
/// damit die Auswahl beim Umschalten an derselben Stelle bleibt.
/// </summary>
public static class KeyboardLayout
{
    public const double KeyUnitPx = 84;
    public const double GapPx = 10;
    public const double WideKeyUnits = 1.5;
    public const double SpaceUnits = 5;

    private static readonly IReadOnlyList<IReadOnlyList<KeySlot>> LettersRows = Place(LetterRows(shifted: false));
    private static readonly IReadOnlyList<IReadOnlyList<KeySlot>> ShiftedRows = Place(LetterRows(shifted: true));
    private static readonly IReadOnlyList<IReadOnlyList<KeySlot>> SymbolRows = Place(SymbolKeyRows());

    /// <summary>Breite der breitesten Reihe in Tasteneinheiten.</summary>
    public static double WidthUnits { get; } = LettersRows.Max(r => r[^1].Left + r[^1].Key.Width);

    public static IReadOnlyList<IReadOnlyList<KeySlot>> Rows(KeyboardLayer layer) => layer switch
    {
        KeyboardLayer.Shifted => ShiftedRows,
        KeyboardLayer.Symbols => SymbolRows,
        _ => LettersRows,
    };

    /// <summary>Breite in Pixeln; breite Tasten schließen die Lücken ein, die sie überspannen.</summary>
    public static double PixelWidth(double units) => units * (KeyUnitPx + GapPx) - GapPx;

    public static double PixelLeft(double units) => units * (KeyUnitPx + GapPx);

    private static List<List<KeyDef>> LetterRows(bool shifted)
    {
        string digits = shifted ? "! \" § $ % & / ( ) = ?" : "1 2 3 4 5 6 7 8 9 0 ß";
        return
        [
            Chars(digits),
            Chars(Case("q w e r t z u i o p ü", shifted)),
            Chars(Case("a s d f g h j k l ö ä", shifted)),
            [new(KeyKind.Shift, "⇧", WideKeyUnits), .. Chars(Case("y x c v b n m", shifted)), new(KeyKind.Char, "-"), Backspace()],
            BottomRow("?123"),
        ];
    }

    private static List<List<KeyDef>> SymbolKeyRows() =>
    [
        Chars("1 2 3 4 5 6 7 8 9 0 €"),
        Chars("! \" # $ % & ' ( ) * +"),
        // Der Punkt liegt schon in der unteren Reihe; an seiner Stelle steht der Gravis, den WLAN-Passwörter enthalten dürfen.
        Chars(", - ` / : ; < = > ? _"),
        [new(KeyKind.Text, "www.", WideKeyUnits), .. Chars("[ ] { } \\ | ~ ^"), Backspace()],
        BottomRow("ABC"),
    ];

    private static List<KeyDef> BottomRow(string layerLabel) =>
    [
        new(KeyKind.Symbols, layerLabel, WideKeyUnits),
        new(KeyKind.Char, "@"),
        new(KeyKind.Space, "", SpaceUnits),
        new(KeyKind.Text, ".de"),
        new(KeyKind.Text, ".com"),
        new(KeyKind.Char, "."),
        new(KeyKind.Enter, "↵", WideKeyUnits),
    ];

    private static KeyDef Backspace() => new(KeyKind.Backspace, "⌫", WideKeyUnits);

    private static List<KeyDef> Chars(string spaced) => spaced.Split(' ').Select(c => new KeyDef(KeyKind.Char, c)).ToList();

    private static string Case(string spaced, bool upper) => upper ? spaced.ToUpperInvariant() : spaced;

    private static IReadOnlyList<IReadOnlyList<KeySlot>> Place(List<List<KeyDef>> rows)
    {
        double widest = rows.Max(r => r.Sum(k => k.Width));
        var placed = new List<IReadOnlyList<KeySlot>>(rows.Count);
        foreach (var row in rows)
        {
            double left = (widest - row.Sum(k => k.Width)) / 2;
            var slots = new List<KeySlot>(row.Count);
            foreach (var key in row)
            {
                slots.Add(new KeySlot(key, left));
                left += key.Width;
            }
            placed.Add(slots);
        }
        return placed;
    }
}
