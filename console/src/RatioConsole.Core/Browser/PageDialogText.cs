namespace RatioConsole.Core.Browser;

/// <summary>Text eines Seitendialogs (confirm, prompt) als Titel eines Blatts der Konsole.</summary>
public static class PageDialogText
{
    /// <summary>Der Titel bricht nicht um; mehr Zeichen passen in 44 px nicht in eine Zeile.</summary>
    public const int MaxTitleLength = 60;
    public const string EmptyTitle = "Die Seite fragt";
    private const char Ellipsis = '…';

    /// <summary>Erste nicht leere Zeile, gekürzt; Seiten schicken auch lange Texte mit Zeilenumbrüchen.</summary>
    public static string TitleFor(string? message)
    {
        string? line = message?.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
        if (line is null) return EmptyTitle;
        if (line.Length <= MaxTitleLength) return line;
        int cut = MaxTitleLength - 1;
        // Ein halbes Zeichenpaar (Emoji) würde als Ersatzzeichen erscheinen.
        if (char.IsHighSurrogate(line[cut - 1])) cut--;
        return line[..cut].TrimEnd() + Ellipsis;
    }
}
