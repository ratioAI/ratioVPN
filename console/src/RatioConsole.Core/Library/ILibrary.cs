namespace RatioConsole.Core.Library;

/// <summary>Die Bibliothek, wie die Oberfläche sie sieht: gefundene Spiele plus Nutzerdaten.</summary>
public interface ILibrary
{
    IReadOnlyList<GameEntry> Games { get; }

    /// <summary>Spiele oder Nutzerdaten haben sich geändert. Kann aus einem Hintergrund-Thread kommen.</summary>
    event Action? Changed;

    GameUserData DataFor(string gameId);

    /// <summary>Ändert die Nutzerdaten eines Spiels und speichert sie.</summary>
    void Update(string gameId, Action<GameUserData> change);

    Task RescanAsync(CancellationToken cancellationToken = default);
}

/// <summary>Findet die installierten Spiele einer Quelle. Liest nur, ändert nichts.</summary>
public interface ILibraryScanner
{
    GameSource Source { get; }

    /// <summary>Übersprungene Einträge kommen nach <paramref name="problems"/>, damit ein kaputter Eintrag nicht die ganze Quelle kostet.</summary>
    IEnumerable<GameEntry> Scan(ICollection<ScanProblem> problems);
}

/// <summary>Lesezugriff auf Dateien, damit Scanner mit Beispieldateien getestet werden können.</summary>
public interface IFileSystemReader
{
    bool FileExists(string path);
    bool DirectoryExists(string path);
    string ReadAllText(string path);
    IEnumerable<string> EnumerateFiles(string directory, string searchPattern);
    IEnumerable<string> EnumerateDirectories(string directory);
}

public enum RegistryRoot
{
    LocalMachine,
    CurrentUser,
}

/// <summary>Lesezugriff auf die Registry. Pfade ohne Wurzel, z. B. SOFTWARE\Valve\Steam.</summary>
public interface IRegistryReader
{
    string? GetString(RegistryRoot root, string keyPath, string valueName);
    IReadOnlyList<string> GetSubKeyNames(RegistryRoot root, string keyPath);
}

/// <summary>Bekannte Windows-Ordner, für Tests frei wählbar.</summary>
public sealed record SystemFolders(
    string ProgramData,
    string ProgramFiles,
    string ProgramFilesX86,
    string LocalAppData,
    string RoamingAppData,
    string UserProfile,
    string Desktop,
    string WindowsDirectory);
