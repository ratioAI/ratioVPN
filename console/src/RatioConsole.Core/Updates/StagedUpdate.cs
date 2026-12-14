namespace RatioConsole.Core.Updates;

/// <summary>
/// Ein geladenes und geprüftes Update unter <c>updates\&lt;Version&gt;\</c>: das Paket und console-latest.json. Die
/// Konsole legt es dort ab, der Wächter spielt es beim nächsten Start ein.
/// </summary>
public sealed class StagedUpdate
{
    public const string ManifestFileName = ReleaseFeed.ManifestAssetName;

    /// <summary>Endung des Ordners, solange er noch befüllt wird; erst das Umbenennen macht das Update sichtbar.</summary>
    private const string UnfinishedSuffix = ".download";

    private StagedUpdate(ConsoleUpdateManifest manifest, string folder)
    {
        Manifest = manifest;
        Folder = folder;
        UpdatesDirectory = Path.GetDirectoryName(folder) ?? folder;
    }

    public ConsoleUpdateManifest Manifest { get; }
    public string Folder { get; }
    public string UpdatesDirectory { get; }
    public string ZipPath => Path.Combine(Folder, Manifest.Zip);

    /// <summary>Neuestes vollständig abgelegtes Update, das neuer ist als die installierte Version; sonst null.</summary>
    public static StagedUpdate? TryGetPending(string updatesDirectory, ConsoleVersion installed)
    {
        StagedUpdate? newest = null;
        foreach (var folder in ListFolders(updatesDirectory))
        {
            var staged = TryRead(folder);
            if (staged is null || staged.Manifest.Version <= installed) continue;
            if (newest is null || staged.Manifest.Version > newest.Manifest.Version) newest = staged;
        }
        return newest;
    }

    /// <summary>Legt ein geprüftes Paket ab; <paramref name="downloadedZip"/> wird dabei verschoben.</summary>
    /// <exception cref="FormatException">Das Manifest ist ungültig.</exception>
    public static StagedUpdate Stage(string updatesDirectory, byte[] manifestBytes, string downloadedZip)
    {
        var manifest = ConsoleUpdateManifest.Parse(manifestBytes);
        var folder = Path.Combine(updatesDirectory, manifest.Version.ToString());
        var unfinished = folder + UnfinishedSuffix;
        DeleteIfExists(unfinished);
        Directory.CreateDirectory(unfinished);
        File.Move(downloadedZip, Path.Combine(unfinished, manifest.Zip));
        File.WriteAllBytes(Path.Combine(unfinished, ManifestFileName), manifestBytes);
        DeleteIfExists(folder);
        Directory.Move(unfinished, folder);
        return new StagedUpdate(manifest, folder);
    }

    /// <summary>Entfernt alle abgelegten Updates, z. B. nach dem Einspielen oder wenn eines beschädigt ist.</summary>
    public static void RemoveAll(string updatesDirectory)
    {
        if (!Directory.Exists(updatesDirectory)) return;
        foreach (var folder in Directory.EnumerateDirectories(updatesDirectory)) Directory.Delete(folder, recursive: true);
    }

    private static IReadOnlyList<string> ListFolders(string updatesDirectory)
    {
        try
        {
            return Directory.Exists(updatesDirectory) ? Directory.GetDirectories(updatesDirectory) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Ohne lesbaren Ordner gibt es kein Update; Konsole und Wächter starten trotzdem.
            return [];
        }
    }

    private static StagedUpdate? TryRead(string folder)
    {
        if (!ConsoleVersion.TryParse(Path.GetFileName(folder), out var version)) return null;
        var manifestPath = Path.Combine(folder, ManifestFileName);
        if (!File.Exists(manifestPath)) return null;
        try
        {
            var manifest = ConsoleUpdateManifest.Parse(File.ReadAllBytes(manifestPath));
            var staged = new StagedUpdate(manifest, folder);
            return manifest.Version == version && File.Exists(staged.ZipPath) ? staged : null;
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
        {
            // Ein unlesbarer Ordner ist kein Update; der nächste Download legt ihn neu an.
            return null;
        }
    }

    private static void DeleteIfExists(string folder)
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }
}
