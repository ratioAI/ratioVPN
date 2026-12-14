using System.Collections.Generic;
using System.IO;
using System.Linq;
using RatioConsole.Core.Library;

namespace RatioConsole.App.Windows;

/// <summary>Echtes Dateisystem für die Scanner. Fehlende Ordner ergeben leere Listen statt Fehler.</summary>
public sealed class FileSystemReader : IFileSystemReader
{
    /// <summary>Launcher-Dateien sind klein; eine größere Datei ist kaputt oder fremd und kommt nicht in den Speicher.</summary>
    public const long MaxFileBytes = 16 * 1024 * 1024;

    /// <summary>Wie Directory.EnumerateFiles ohne Optionen, nur ohne Abbruch an einem gesperrten Eintrag.</summary>
    private static readonly EnumerationOptions Options = new() { IgnoreInaccessible = true, AttributesToSkip = 0 };

    public bool FileExists(string path) => File.Exists(path);

    public bool DirectoryExists(string path) => Directory.Exists(path);

    public string ReadAllText(string path)
    {
        var length = new FileInfo(path).Length;
        if (length > MaxFileBytes) throw new IOException($"{path} ist mit {length} Bytes zu groß.");
        return File.ReadAllText(path);
    }

    /// <summary>Sofort gelesen, damit Fehler beim Aufzählen hier entstehen und der Scanner sie als Lesefehler sieht.</summary>
    public IEnumerable<string> EnumerateFiles(string directory, string searchPattern) =>
        Directory.Exists(directory) ? Directory.EnumerateFiles(directory, searchPattern, Options).ToList() : [];

    public IEnumerable<string> EnumerateDirectories(string directory) =>
        Directory.Exists(directory) ? Directory.EnumerateDirectories(directory, "*", Options).ToList() : [];
}
