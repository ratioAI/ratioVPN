using RatioConsole.Core.Input;
using RatioConsole.Core.Keyboard;

namespace RatioConsole.Tests.Keyboard;

public class KeyboardLayoutTests
{
    [Fact]
    public void Layout_QwertzHasUmlautsAndShortcuts()
    {
        var rows = KeyboardLayout.Rows(KeyboardLayer.Letters);
        var labels = rows.Select(r => string.Join(" ", r.Select(s => s.Key.Label))).ToList();

        Assert.Equal("1 2 3 4 5 6 7 8 9 0 ß", labels[0]);
        Assert.Equal("q w e r t z u i o p ü", labels[1]);
        Assert.Equal("a s d f g h j k l ö ä", labels[2]);
        Assert.Equal(KeyKind.Shift, rows[3][0].Key.Kind);
        Assert.Equal("y x c v b n m -", string.Join(" ", rows[3].Skip(1).Take(8).Select(s => s.Key.Label)));
        Assert.Equal(KeyKind.Backspace, rows[3][^1].Key.Kind);

        var bottom = rows[4].Select(s => s.Key).ToList();
        Assert.Equal([KeyKind.Symbols, KeyKind.Char, KeyKind.Space, KeyKind.Text, KeyKind.Text, KeyKind.Char, KeyKind.Enter],
            bottom.Select(k => k.Kind));
        Assert.Equal(["?123", "@", ".de", ".com", "."], bottom.Where(k => k.Kind is KeyKind.Symbols or KeyKind.Char or KeyKind.Text).Select(k => k.Label));
        Assert.Equal(5, bottom[2].Width);
    }

    [Fact]
    public void Layout_ShiftedUppercasesLettersAndRowOne()
    {
        var rows = KeyboardLayout.Rows(KeyboardLayer.Shifted);

        Assert.Equal("! \" § $ % & / ( ) = ?", string.Join(" ", rows[0].Select(s => s.Key.Label)));
        Assert.Equal("Q W E R T Z U I O P Ü", string.Join(" ", rows[1].Select(s => s.Key.Label)));
        Assert.Equal("A S D F G H J K L Ö Ä", string.Join(" ", rows[2].Select(s => s.Key.Label)));
    }

    [Fact]
    public void Layout_SymbolsHaveCommonPunctuation()
    {
        var all = KeyboardLayout.Rows(KeyboardLayer.Symbols).SelectMany(r => r).Select(s => s.Key.Label).ToHashSet();

        foreach (var symbol in new[] { ":", ";", ",", "_", "#", "+", "*", "'", "~", "<", ">", "[", "]", "{", "}", "\\", "|", "€", "0", "9" })
            Assert.Contains(symbol, all);
    }

    [Fact]
    public void Layout_EveryPrintableAsciiCharIsReachable()
    {
        var outputs = Enum.GetValues<KeyboardLayer>()
            .SelectMany(KeyboardLayout.Rows)
            .SelectMany(r => r)
            .Select(s => s.Key.Output)
            .Where(o => o is { Length: 1 })
            .Select(o => o![0])
            .ToHashSet();

        for (char c = ' '; c <= '~'; c++) Assert.True(outputs.Contains(c), $"'{c}' fehlt");
    }

    [Fact]
    public void Layout_AllLayersShareTheSameGeometry()
    {
        var letters = KeyboardLayout.Rows(KeyboardLayer.Letters);
        foreach (var layer in new[] { KeyboardLayer.Shifted, KeyboardLayer.Symbols })
        {
            var other = KeyboardLayout.Rows(layer);
            Assert.Equal(letters.Count, other.Count);
            for (int r = 0; r < letters.Count; r++)
                Assert.Equal(letters[r].Select(s => (s.Left, s.Key.Width)), other[r].Select(s => (s.Left, s.Key.Width)));
        }
    }
}

public class KeyboardGridTests
{
    [Fact]
    public void Grid_MovesByVisualColumn()
    {
        var grid = new KeyboardGrid();
        Assert.Equal("q", grid.Current.Label);

        Assert.True(grid.Move(UiAction.Down));
        Assert.Equal("a", grid.Current.Label);

        MoveTo(grid, "v");
        Assert.True(grid.Move(UiAction.Down));
        Assert.Equal(KeyKind.Space, grid.Current.Kind);

        // Die Leertaste liegt mittig unter c und v; zurück geht es dorthin, woher man kam.
        Assert.True(grid.Move(UiAction.Up));
        Assert.Equal("v", grid.Current.Label);

        Assert.True(grid.Move(UiAction.Up));
        Assert.Equal("g", grid.Current.Label);

        MoveTo(grid, "ä");
        Assert.True(grid.Move(UiAction.Down));
        Assert.Equal(KeyKind.Backspace, grid.Current.Kind);
        Assert.True(grid.Move(UiAction.Down));
        Assert.Equal(KeyKind.Enter, grid.Current.Kind);
    }

    [Fact]
    public void Grid_WrapsNothing()
    {
        var grid = new KeyboardGrid();
        Assert.False(grid.Move(UiAction.Left));
        Assert.Equal("q", grid.Current.Label);

        Assert.True(grid.Move(UiAction.Up));
        Assert.False(grid.Move(UiAction.Up));
        Assert.Equal("1", grid.Current.Label);

        while (grid.Move(UiAction.Right)) { }
        Assert.Equal("ß", grid.Current.Label);
        Assert.False(grid.Move(UiAction.Right));

        while (grid.Move(UiAction.Down)) { }
        Assert.Equal(KeyKind.Enter, grid.Current.Kind);
        Assert.False(grid.Move(UiAction.Down));
    }

    [Fact]
    public void Grid_ShiftIsOneShot()
    {
        var grid = new KeyboardGrid();
        Assert.True(grid.ToggleShift().ChangedLayer);
        Assert.Equal(KeyboardLayer.Shifted, grid.Layer);

        Assert.Equal("Q", grid.Press().Text);
        Assert.Equal(KeyboardLayer.Letters, grid.Layer);
        Assert.Equal("q", grid.Press().Text);

        // Zweimal Umschalten hält die Großschreibung, ein drittes Mal löst sie.
        grid.ToggleShift();
        grid.ToggleShift();
        Assert.True(grid.IsCapsLock);
        Assert.Equal("Q", grid.Press().Text);
        Assert.Equal("Q", grid.Press().Text);
        grid.ToggleShift();
        Assert.False(grid.IsCapsLock);
        Assert.Equal(KeyboardLayer.Letters, grid.Layer);
    }

    [Fact]
    public void Grid_SpecialKeysAndSymbolLayer()
    {
        var grid = new KeyboardGrid();
        MoveTo(grid, ".de");
        Assert.Equal(".de", grid.Press().Text);

        grid.Move(UiAction.Right);
        grid.Move(UiAction.Right);
        grid.Move(UiAction.Right);
        Assert.Equal(TextKey.Enter, grid.Press().Key);

        Assert.True(grid.ToggleSymbols().ChangedLayer);
        Assert.Equal(KeyboardLayer.Symbols, grid.Layer);
        Assert.True(grid.ToggleShift().IsNone);
        grid.ToggleSymbols();
        Assert.Equal(KeyboardLayer.Letters, grid.Layer);
    }

    private static void MoveTo(KeyboardGrid grid, string label)
    {
        for (int row = 0; row < grid.Rows.Count; row++)
        {
            int index = grid.Rows[row].ToList().FindIndex(s => s.Key.Label == label);
            if (index < 0) continue;
            while (grid.Row > row) grid.Move(UiAction.Up);
            while (grid.Row < row) grid.Move(UiAction.Down);
            while (grid.Index > index) grid.Move(UiAction.Left);
            while (grid.Index < index) grid.Move(UiAction.Right);
            return;
        }
        throw new ArgumentException(label);
    }
}

public class TextEditTests
{
    [Fact]
    public void TextEdit_CaretAndBackspace()
    {
        var edit = new TextEdit("Hallo");
        Assert.Equal(5, edit.Caret);

        Assert.True(edit.MoveLeft());
        Assert.True(edit.MoveLeft());
        edit.Insert("X");
        Assert.Equal("HalXlo", edit.Text);
        Assert.Equal(4, edit.Caret);

        Assert.True(edit.Backspace());
        Assert.True(edit.Backspace());
        Assert.Equal("Halo", edit.Text);
        Assert.Equal("Ha", edit.BeforeCaret);
        Assert.Equal("lo", edit.AfterCaret);

        while (edit.MoveLeft()) { }
        Assert.False(edit.Backspace());
        Assert.Equal(0, edit.Caret);
        while (edit.MoveRight()) { }
        Assert.Equal(4, edit.Caret);
    }

    [Fact]
    public void TextEdit_KeepsSurrogatePairsWhole()
    {
        var edit = new TextEdit("a\U0001F600");
        Assert.True(edit.MoveLeft());
        Assert.Equal(1, edit.Caret);
        Assert.True(edit.MoveRight());
        Assert.True(edit.Backspace());
        Assert.Equal("a", edit.Text);
    }

    [Fact]
    public void TextEdit_MasksPasswords()
    {
        Assert.Equal("•••", TextEdit.Mask("abc"));
        Assert.Equal("••", TextEdit.Mask("a\U0001F600"));
        Assert.Equal("", TextEdit.Mask(""));
    }
}
