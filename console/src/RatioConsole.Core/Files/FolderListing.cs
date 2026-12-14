namespace RatioConsole.Core.Files;

public enum FolderItemKind
{
    Drive,
    Folder,
    File,
}

public sealed record FolderItem(string Name, string Path, FolderItemKind Kind);

/// <summary>Inhalt eines Ordners; IsTruncated, wenn mehr Einträge da waren, als die Auswahl zeigt.</summary>
public sealed record FolderContent(IReadOnlyList<FolderItem> Items, bool IsTruncated);

/// <summary>
/// Liest Laufwerke und Ordner für die Dateiauswahl. Verknüpfte Ordner (Junctions, symbolische Links) werden nie
/// betreten, damit die Auswahl nicht im Kreis läuft; versteckte und Systemeinträge bleiben weg wie im Explorer.
/// </summary>
public static class FolderListing
{
    /// <summary>Mehr Zeilen machen die Liste mit dem Controller ohnehin unbrauchbar und den Aufbau langsam.</summary>
    public const int MaxEntries = 500;

    private static readonly EnumerationOptions FolderOptions = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
    };

    /// <summary>Dateien in Cloud-Ordnern sind Reparse-Punkte, werden aber nur gewählt, nicht betreten.</summary>
    private static readonly EnumerationOptions FileOptions = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
    };

    /// <summary>Erst Unterordner, dann Dateien mit einer der Endungen (mit Punkt, Groß-/Kleinschreibung egal).</summary>
    /// <exception cref="IOException">Der Ordner fehlt oder das Laufwerk ist nicht bereit.</exception>
    /// <exception cref="UnauthorizedAccessException">Der Ordner darf nicht gelesen werden.</exception>
    public static FolderContent List(string folder, IReadOnlyCollection<string> extensions)
    {
        EnsureReadable(folder);
        var directory = new DirectoryInfo(folder);
        var folders = directory.EnumerateDirectories("*", FolderOptions)
            .Take(MaxEntries + 1)
            .Select(d => new FolderItem(d.Name, d.FullName, FolderItemKind.Folder))
            .ToList();
        var files = directory.EnumerateFiles("*", FileOptions)
            .Where(f => extensions.Contains(f.Extension, StringComparer.OrdinalIgnoreCase))
            .Take(MaxEntries + 1 - Math.Min(folders.Count, MaxEntries))
            .Select(f => new FolderItem(f.Name, f.FullName, FolderItemKind.File))
            .ToList();

        var items = ByName(folders).Concat(ByName(files)).ToList();
        bool isTruncated = items.Count > MaxEntries;
        return new FolderContent(isTruncated ? items[..MaxEntries] : items, isTruncated);
    }

    /// <summary>
    /// IgnoreInaccessible verschluckt auch ein Zugriffsverbot auf den Ordner selbst und liefert dann eine leere Liste.
    /// Ohne diese Option wirft das Öffnen, und die Auswahl zeigt „Nicht lesbar“ statt „Leer“.
    /// </summary>
    private static void EnsureReadable(string folder)
    {
        using var probe = Directory.EnumerateFileSystemEntries(folder).GetEnumerator();
        probe.MoveNext();
    }

    /// <summary>Bereite Laufwerke; ein Kartenleser ohne Karte oder ein getrenntes Netzlaufwerk fehlt einfach.</summary>
    public static IReadOnlyList<FolderItem> ListDrives() =>
        DriveInfo.GetDrives()
            .Where(IsReady)
            .Select(drive => new FolderItem(DriveName(drive), drive.RootDirectory.FullName, FolderItemKind.Drive))
            .ToList();

    /// <summary>Übergeordneter Ordner; null an der Wurzel eines Laufwerks.</summary>
    public static string? ParentOf(string folder) =>
        Directory.GetParent(Path.TrimEndingDirectorySeparator(folder))?.FullName;

    private static IEnumerable<FolderItem> ByName(IEnumerable<FolderItem> items) =>
        items.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase);

    private static bool IsReady(DriveInfo drive)
    {
        try
        {
            return drive.IsReady;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>„Spiele (D:)“ mit Bezeichnung, sonst „Laufwerk D:“.</summary>
    private static string DriveName(DriveInfo drive)
    {
        var letter = Path.TrimEndingDirectorySeparator(drive.Name);
        try
        {
            var label = drive.VolumeLabel.Trim();
            return label.Length > 0 ? $"{label} ({letter})" : $"Laufwerk {letter}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"Laufwerk {letter}";
        }
    }
}
