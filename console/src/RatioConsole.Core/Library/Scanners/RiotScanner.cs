using System.Text.Json;
using System.Text.RegularExpressions;
using RatioConsole.Core.Library.Formats;

namespace RatioConsole.Core.Library.Scanners;

/// <summary>Riot-Spiele aus den Metadaten des Riot Clients; gestartet wird immer über RiotClientServices.exe.</summary>
public sealed partial class RiotScanner : ILibraryScanner
{
    private const string LiveSuffix = ".live";
    /// <summary>Der Client selbst legt ebenfalls Metadaten an, ist aber kein Spiel.</summary>
    private const string ClientProduct = "riot_client";

    private static readonly Dictionary<string, string> Titles = new(StringComparer.Ordinal)
    {
        ["league_of_legends"] = "League of Legends",
        ["valorant"] = "VALORANT",
        ["bacon"] = "Legends of Runeterra",
    };

    private readonly IFileSystemReader _files;
    private readonly SystemFolders _folders;

    public RiotScanner(IFileSystemReader files, SystemFolders folders)
    {
        _files = files;
        _folders = folders;
    }

    public GameSource Source => GameSource.Riot;

    public IEnumerable<GameEntry> Scan(ICollection<ScanProblem> problems)
    {
        var games = new List<GameEntry>();
        var riotData = WindowsPath.Combine(_folders.ProgramData, "Riot Games");
        var installs = WindowsPath.Combine(riotData, "RiotClientInstalls.json");
        if (!_files.FileExists(installs)) return games;

        var client = ReadClientPath(_files.ReadAllText(installs));
        if (client is null || !_files.FileExists(client))
        {
            problems.Add(new ScanProblem(Source, $"RiotClientServices.exe nicht gefunden ({client ?? "rc_default fehlt"})."));
            return games;
        }

        var metadata = WindowsPath.Combine(riotData, "Metadata");
        foreach (var folder in _files.EnumerateDirectories(metadata))
        {
            try
            {
                if (ReadProduct(folder, client) is { } game) games.Add(game);
            }
            catch (Exception ex) when (ScanProblem.IsReadFailure(ex))
            {
                problems.Add(new ScanProblem(Source, $"{folder}: {ex.Message}"));
            }
        }
        return games;
    }

    private static string? ReadClientPath(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new FormatException("RiotClientInstalls.json ist kein JSON-Objekt.");
        if (!root.TryGetProperty("rc_default", out var value) || value.ValueKind != JsonValueKind.String) return null;
        var path = ScanInput.Clean(value.GetString());
        return path is null ? null : WindowsPath.Normalize(path);
    }

    private GameEntry? ReadProduct(string folder, string client)
    {
        var folderName = WindowsPath.GetFileName(folder);
        if (!folderName.EndsWith(LiveSuffix, StringComparison.OrdinalIgnoreCase)) return null;
        var product = folderName[..^LiveSuffix.Length];
        if (product == ClientProduct) return null;
        // Die Produkt-ID landet als Startargument im Client; nur bekannte Zeichen kommen durch.
        if (!ProductId().IsMatch(product)) throw new FormatException($"Produkt „{product}“ hat einen ungültigen Namen.");

        var settings = WindowsPath.Combine(folder, $"{folderName}.product_settings.yaml");
        if (!_files.FileExists(settings)) return null;
        var installPath = SimpleYaml.Parse(_files.ReadAllText(settings)).GetValueOrDefault("product_install_full_path");
        if (installPath is null || !_files.DirectoryExists(installPath)) return null;

        return new GameEntry
        {
            Id = GameEntry.MakeId(Source, product),
            Title = Titles.GetValueOrDefault(product) ?? char.ToUpperInvariant(product[0]) + product[1..],
            Source = Source,
            Launch = LaunchTarget.ForExecutable(client, [$"--launch-product={product}", "--launch-patchline=live"], WindowsPath.GetDirectoryName(client)),
            InstallDirectory = WindowsPath.Normalize(installPath),
        };
    }

    [GeneratedRegex("^[a-z0-9_]+$")]
    private static partial Regex ProductId();
}
