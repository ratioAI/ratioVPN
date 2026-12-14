using RatioConsole.Core.Library.Formats;

namespace RatioConsole.Core.Library.Scanners;

/// <summary>GOG-Spiele aus der Registry; gestartet wird die exe direkt, ohne GOG Galaxy.</summary>
public sealed class GogScanner : ILibraryScanner
{
    private const string GamesKey = @"SOFTWARE\WOW6432Node\GOG.com\Games";

    private readonly IFileSystemReader _files;
    private readonly IRegistryReader _registry;

    public GogScanner(IFileSystemReader files, IRegistryReader registry)
    {
        _files = files;
        _registry = registry;
    }

    public GameSource Source => GameSource.Gog;

    public IEnumerable<GameEntry> Scan(ICollection<ScanProblem> problems)
    {
        var games = new List<GameEntry>();
        foreach (var id in _registry.GetSubKeyNames(RegistryRoot.LocalMachine, GamesKey))
        {
            var key = $@"{GamesKey}\{id}";
            var installDir = Value(key, "path");
            // Nach dem Deinstallieren bleibt der Schlüssel manchmal stehen; dann fehlt nur der Ordner.
            if (installDir is null || !_files.DirectoryExists(installDir)) continue;

            var name = Value(key, "gameName");
            var exe = Value(key, "exe");
            if (name is null || exe is null)
            {
                problems.Add(new ScanProblem(Source, $"GOG-Eintrag {id} („{name}“) ohne Namen oder exe."));
                continue;
            }
            games.Add(CreateEntry(id, name, WindowsPath.Normalize(installDir), exe, Value(key, "workingDir"), Value(key, "launchParam")));
        }
        return games;
    }

    private GameEntry CreateEntry(string id, string name, string installDir, string exe, string? workingDir, string? launchParam)
    {
        var exePath = InInstallDir(installDir, exe);
        var workingDirectory = workingDir is null ? WindowsPath.GetDirectoryName(exePath) : InInstallDir(installDir, workingDir);
        return new GameEntry
        {
            Id = GameEntry.MakeId(Source, id),
            Title = name,
            Source = Source,
            Launch = LaunchTarget.ForExecutable(exePath, CommandLine.Split(launchParam), workingDirectory),
            InstallDirectory = installDir,
        };
    }

    /// <summary>GOG schreibt meist volle Pfade; relative beziehen sich auf den Spielordner.</summary>
    private static string InInstallDir(string installDir, string path) =>
        WindowsPath.IsRooted(path) ? WindowsPath.Normalize(path) : WindowsPath.Combine(installDir, path);

    private string? Value(string key, string name) => ScanInput.Clean(_registry.GetString(RegistryRoot.LocalMachine, key, name));
}
