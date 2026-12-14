using System.Globalization;
using RatioConsole.Core.Input;

namespace RatioConsole.Core.Keyboard;

/// <summary>
/// Text mit Cursor für die Eingabezeile der Bildschirmtastatur. Cursor und Löschen springen über
/// Ersatzzeichenpaare (z. B. Emoji vom Handy), damit nie ein halbes Zeichen stehen bleibt.
/// </summary>
public sealed class TextEdit
{
    public const char MaskChar = '•';

    private string _text;

    public TextEdit(string text = "")
    {
        _text = text;
        Caret = text.Length;
    }

    public string Text => _text;
    public int Caret { get; private set; }
    public string BeforeCaret => _text[..Caret];
    public string AfterCaret => _text[Caret..];

    /// <summary>Ein Punkt je sichtbarem Zeichen, für Passwörter.</summary>
    public static string Mask(string text) => new(MaskChar, new StringInfo(text).LengthInTextElements);

    public void Insert(string text)
    {
        _text = _text.Insert(Caret, text);
        Caret += text.Length;
    }

    public bool Backspace()
    {
        if (Caret == 0) return false;
        int width = StepBack();
        _text = _text.Remove(Caret - width, width);
        Caret -= width;
        return true;
    }

    public bool MoveLeft()
    {
        if (Caret == 0) return false;
        Caret -= StepBack();
        return true;
    }

    public bool MoveRight()
    {
        if (Caret == _text.Length) return false;
        bool isPair = Caret + 1 < _text.Length && char.IsSurrogatePair(_text[Caret], _text[Caret + 1]);
        Caret += isPair ? 2 : 1;
        return true;
    }

    /// <summary>Wendet Löschen und Cursortasten an; Enter und Tab ändern den Text nicht.</summary>
    public bool Apply(TextKey key) => key switch
    {
        TextKey.Backspace => Backspace(),
        TextKey.Left => MoveLeft(),
        TextKey.Right => MoveRight(),
        _ => false,
    };

    private int StepBack() => Caret >= 2 && char.IsSurrogatePair(_text[Caret - 2], _text[Caret - 1]) ? 2 : 1;
}
