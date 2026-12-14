using System.Text.Json;

namespace RatioConsole.Core.Library.Scanners;

/// <summary>Epic-Spiele aus den .item-Manifesten des Epic Games Launchers.</summary>
public sealed class EpicScanner : ILibraryScanner
{
    private const string GamesCategory = "games";

    private readonly IFileSystemReader _files;
    private readonly SystemFolders _folders;

    public EpicScanner(IFileSystemReader files, SystemFolders folders)
    {
        _files = files;
        _folders = folders;
    }

    public GameSource Source => GameSource.Epic;

    public IEnumerable<GameEntry> Scan(ICollection<ScanProblem> problems)
    {
        var games = new List<GameEntry>();
        var manifests = WindowsPath.Combine(_folders.ProgramData, "Epic", "EpicGamesLauncher", "Data", "Manifests");
        if (!_files.DirectoryExists(manifests)) return games;

        foreach (var file in _files.EnumerateFiles(manifests, "*.item"))
        {
            try
            {
                if (ReadManifest(_files.ReadAllText(file)) is { } game) games.Add(game);
            }
            catch (Exception ex) when (ScanProblem.IsReadFailure(ex))
            {
                problems.Add(new ScanProblem(Source, $"{file}: {ex.Message}"));
            }
        }
        return games;
    }

    private GameEntry? ReadManifest(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new FormatException("Manifest ist kein JSON-Objekt.");
        if (!IsCompleteGame(root)) return null;

        var appName = RequiredString(root, "AppName");
        var catalogNamespace = RequiredString(root, "CatalogNamespace");
        var catalogItemId = RequiredString(root, "CatalogItemId");
        var location = OptionalString(root, "InstallLocation");
        return new GameEntry
        {
            Id = GameEntry.MakeId(Source, appName),
            Title = OptionalString(root, "DisplayName") ?? appName,
            Source = Source,
            Launch = LaunchTarget.ForUri(
                $"com.epicgames.launcher://apps/{Uri.EscapeDataString(catalogNamespace)}%3A{Uri.EscapeDataString(catalogItemId)}" +
                $"%3A{Uri.EscapeDataString(appName)}?action=launch&silent=true"),
            InstallDirectory = location is null ? null : WindowsPath.Normalize(location),
        };
    }

    /// <summary>
    /// Nur fertig installierte Spiele: Engines und Plugins haben keine Kategorie „games“. Zusatzinhalte tragen das
    /// Hauptspiel in MainGameAppName und würden sonst doppelt erscheinen.
    /// </summary>
    private static bool IsCompleteGame(JsonElement root)
    {
        if (root.TryGetProperty("bIsIncompleteInstall", out var incomplete) && incomplete.ValueKind == JsonValueKind.True) return false;
        if (!root.TryGetProperty("AppCategories", out var categories) || categories.ValueKind != JsonValueKind.Array) return false;
        if (!categories.EnumerateArray().Any(c => c.ValueKind == JsonValueKind.String && c.GetString() == GamesCategory)) return false;

        var mainGame = OptionalString(root, "MainGameAppName");
        return mainGame is null || mainGame == OptionalString(root, "AppName");
    }

    private static string RequiredString(JsonElement root, string name) =>
        OptionalString(root, name) ?? throw new FormatException($"{name} fehlt.");

    private static string? OptionalString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()
            : null;
}
