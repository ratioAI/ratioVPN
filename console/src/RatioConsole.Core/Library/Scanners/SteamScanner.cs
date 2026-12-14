using RatioConsole.Core.Library.Formats;

namespace RatioConsole.Core.Library.Scanners;

/// <summary>Steam-Spiele aus den appmanifest-Dateien aller Bibliotheksordner, auch auf weiteren Laufwerken.</summary>
public sealed class SteamScanner : ILibraryScanner
{
    private const string SteamKey = @"Software\Valve\Steam";
    private const string RedistributablesAppId = "228980";
    /// <summary>StateFlags-Bit „vollständig installiert“; fehlt es, lädt Steam noch herunter.</summary>
    private const long FullyInstalledFlag = 4;

    /// <summary>Werkzeuge, die Steam wie Spiele installiert.</summary>
    private static readonly string[] ToolPrefixes = ["Proton", "Steam Linux Runtime", "Steamworks Common Redistributables", "SteamVR"];

    private readonly IFileSystemReader _files;
    private readonly IRegistryReader _registry;

    public SteamScanner(IFileSystemReader files, IRegistryReader registry)
    {
        _files = files;
        _registry = registry;
    }

    public GameSource Source => GameSource.Steam;

    /// <summary>Steam-Ordner aus der Registry; Steam schreibt ihn mit Schrägstrichen und oft kleingeschrieben.</summary>
    public static string? FindSteamDirectory(IRegistryReader registry)
    {
        var path = registry.GetString(RegistryRoot.CurrentUser, SteamKey, "SteamPath");
        return string.IsNullOrWhiteSpace(path) ? null : WindowsPath.Normalize(path.Trim());
    }

    public IEnumerable<GameEntry> Scan(ICollection<ScanProblem> problems)
    {
        var steam = FindSteamDirectory(_registry);
        if (steam is null || !_files.DirectoryExists(steam)) return [];

        var games = new List<GameEntry>();
        foreach (var library in FindLibraries(steam, problems))
            games.AddRange(ScanLibrary(library, problems));
        return games;
    }

    /// <summary>Die Bibliotheken aus libraryfolders.vdf zuerst, weil dort die Schreibweise der Pfade stimmt.</summary>
    private List<string> FindLibraries(string steam, ICollection<ScanProblem> problems)
    {
        var libraries = new List<string>();
        var file = WindowsPath.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (_files.FileExists(file))
        {
            try
            {
                libraries.AddRange(ReadLibraryFolders(_files.ReadAllText(file)));
            }
            catch (Exception ex) when (ScanProblem.IsReadFailure(ex))
            {
                problems.Add(new ScanProblem(Source, $"{file}: {ex.Message}"));
            }
        }
        libraries.Add(steam);
        return libraries.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Neues Format: Blöcke mit „path“. Altes Format (bis 2021): Zahl als Schlüssel, Pfad als Wert.</summary>
    private static IEnumerable<string> ReadLibraryFolders(string text)
    {
        var folders = VdfReader.Parse(text).Child("libraryfolders");
        if (folders is null) yield break;
        foreach (var node in folders.Children.Values)
        {
            if (node.Value("path") is { Length: > 0 } path) yield return WindowsPath.Normalize(path);
        }
        foreach (var (key, value) in folders.Values)
        {
            if (ScanInput.IsDigits(key) && WindowsPath.IsRooted(value)) yield return WindowsPath.Normalize(value);
        }
    }

    private List<GameEntry> ScanLibrary(string library, ICollection<ScanProblem> problems)
    {
        var games = new List<GameEntry>();
        var steamApps = WindowsPath.Combine(library, "steamapps");
        // Ein abgestecktes Laufwerk ist kein Fehler; seine Spiele fehlen nur, bis es wieder da ist.
        if (!_files.DirectoryExists(steamApps)) return games;

        foreach (var manifest in _files.EnumerateFiles(steamApps, "appmanifest_*.acf"))
        {
            try
            {
                if (ReadManifest(_files.ReadAllText(manifest), steamApps) is { } game) games.Add(game);
            }
            catch (Exception ex) when (ScanProblem.IsReadFailure(ex))
            {
                problems.Add(new ScanProblem(Source, $"{manifest}: {ex.Message}"));
            }
        }
        return games;
    }

    private GameEntry? ReadManifest(string text, string steamApps)
    {
        var state = VdfReader.Parse(text).Child("AppState") ?? throw new FormatException("AppState fehlt.");
        var appId = state.Value("appid");
        var name = state.Value("name");
        var installDir = state.Value("installdir");
        if (!ScanInput.IsDigits(appId)) throw new FormatException("appid fehlt oder ist keine Zahl.");
        if (string.IsNullOrWhiteSpace(name)) throw new FormatException("name fehlt.");
        if (!WindowsPath.IsPlainName(installDir)) throw new FormatException($"installdir „{installDir}“ ist kein Ordnername.");
        if (!IsFullyInstalled(state.Value("StateFlags")) || IsTool(appId, name)) return null;
        // Soundtracks liegen unter steamapps\music, und nach abgebrochenen Deinstallationen bleiben Manifeste liegen.
        var gameFolder = WindowsPath.Combine(steamApps, "common", installDir);
        if (!_files.DirectoryExists(gameFolder)) return null;

        return new GameEntry
        {
            Id = GameEntry.MakeId(Source, appId),
            Title = name.Trim(),
            Source = Source,
            Launch = LaunchTarget.ForUri($"steam://rungameid/{appId}"),
            InstallDirectory = gameFolder,
            SteamAppId = appId,
        };
    }

    private static bool IsFullyInstalled(string? stateFlags) =>
        long.TryParse(stateFlags, out var flags) && (flags & FullyInstalledFlag) != 0;

    private static bool IsTool(string appId, string name) =>
        appId == RedistributablesAppId || ToolPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
}
