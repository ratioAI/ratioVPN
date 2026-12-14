namespace RatioConsole.Core.Library;

/// <summary>Name für ein selbst hinzugefügtes Spiel, bevor der Nutzer etwas anderes festlegt.</summary>
public static class ManualGameTitle
{
    /// <summary>Marken- und Copyright-Zeichen stehen oft im Produktnamen, gehören aber nicht auf eine Kachel.</summary>
    private static readonly char[] LegalMarks = ['®', '™', '©'];

    /// <summary>Produktname aus der .exe ohne Markenzeichen; ohne brauchbaren Namen der Dateiname ohne Endung.</summary>
    public static string From(string path, string? productName)
    {
        var words = (productName ?? "")
            .Split([' ', .. LegalMarks], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return words.Length > 0 ? string.Join(' ', words) : WindowsPath.GetFileNameWithoutExtension(path);
    }
}
