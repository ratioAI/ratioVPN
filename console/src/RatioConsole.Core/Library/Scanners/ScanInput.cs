using System.Diagnostics.CodeAnalysis;

namespace RatioConsole.Core.Library.Scanners;

/// <summary>Prüfungen für Werte aus fremden Dateien und der Registry, bevor sie in Pfade oder Start-URIs wandern.</summary>
internal static class ScanInput
{
    public static bool IsDigits([NotNullWhen(true)] string? value) =>
        !string.IsNullOrEmpty(value) && value.All(char.IsAsciiDigit);

    /// <summary>Leere und nur aus Leerzeichen bestehende Werte zählen als fehlend.</summary>
    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
