namespace RatioConsole.Core.Library.Scanners;

/// <summary>Spiele aus Ubisoft Connect; Titel aus dem Uninstall-Eintrag, sonst der Ordnername.</summary>
public sealed class UbisoftScanner : ILibraryScanner
{
    private const string InstallsKey = @"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs";

    private readonly IFileSystemReader _files;
    private readonly IRegistryReader _registry;

    public UbisoftScanner(IFileSystemReader files, IRegistryReader registry)
    {
        _files = files;
        _registry = registry;
    }

    public GameSource Source => GameSource.Ubisoft;

    public IEnumerable<GameEntry> Scan(ICollection<ScanProblem> problems)
    {
        var games = new List<GameEntry>();
        foreach (var id in _registry.GetSubKeyNames(RegistryRoot.LocalMachine, InstallsKey))
        {
            if (!ScanInput.IsDigits(id))
            {
                problems.Add(new ScanProblem(Source, $"Ubisoft-ID „{id}“ ist keine Zahl."));
                continue;
            }
            var installDir = ScanInput.Clean(_registry.GetString(RegistryRoot.LocalMachine, $@"{InstallsKey}\{id}", "InstallDir"));
            // Ubisoft Connect lässt den Schlüssel nach dem Deinstallieren oft stehen.
            if (installDir is null || !_files.DirectoryExists(installDir)) continue;

            var normalized = WindowsPath.Normalize(installDir);
            games.Add(new GameEntry
            {
                Id = GameEntry.MakeId(Source, id),
                Title = UninstallEntries.DisplayNameOf(_registry, $"Uplay Install {id}") ?? WindowsPath.GetFileName(normalized),
                Source = Source,
                Launch = LaunchTarget.ForUri($"uplay://launch/{id}/0"),
                InstallDirectory = normalized,
            });
        }
        return games;
    }
}
