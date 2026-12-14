using System.Text.Json;
using System.Xml;

namespace RatioConsole.Core.Library;

/// <summary>Etwas, das ein Scanner überspringen musste; landet im Protokoll statt die ganze Quelle zu kosten.</summary>
public sealed record ScanProblem(GameSource Source, string Message)
{
    /// <summary>Fehler beim Lesen fremder Dateien und Registry-Daten, die nur einen Eintrag betreffen sollen.</summary>
    internal static bool IsReadFailure(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or JsonException or XmlException or FormatException;
}
