using RatioConsole.Core.Library.Formats;
using RatioConsole.Core.Settings;

namespace RatioConsole.Core.Library.Scanners;

/// <summary>Spiele, die der Nutzer selbst über „Spiel hinzufügen“ eingetragen hat (.exe oder .lnk).</summary>
public sealed class ManualScanner : ILibraryScanner
{
    private const string ShortcutExtension = ".lnk";
    private const string ExecutableExtension = ".exe";

    private readonly IFileSystemReader _files;
    private readonly IRegistryReader _registry;
    private readonly SystemFolders _folders;
    private readonly LibrarySettings _settings;

    public ManualScanner(IFileSystemReader files, IRegistryReader registry, SystemFolders folders, LibrarySettings settings)
    {
        _files = files;
        _registry = registry;
        _folders = folders;
        _settings = settings;
    }

    public GameSource Source => GameSource.Manual;

    public IEnumerable<GameEntry> Scan(ICollection<ScanProblem> problems)
    {
        var games = new List<GameEntry>();
        foreach (var manual in _settings.ManualGames)
        {
            if (ToEntry(manual) is not { } game)
            {
                problems.Add(new ScanProblem(Source, $"Eigener Eintrag „{manual.Title}“ übersprungen: nur .exe- und .lnk-Dateien gehen ({manual.Path})."));
                continue;
            }
            // Bleibt in der Liste: Das Spiel kann auf einem Laufwerk liegen, das gerade nicht angesteckt ist.
            if (!_files.FileExists(game.Launch.Target))
                problems.Add(new ScanProblem(Source, $"Datei für „{game.Title}“ fehlt: {game.Launch.Target}"));
            games.Add(game);
        }
        return games;
    }

    private GameEntry? ToEntry(ManualGame manual)
    {
        if (string.IsNullOrWhiteSpace(manual.Id) || string.IsNullOrWhiteSpace(manual.Path)) return null;

        var path = WindowsPath.Normalize(manual.Path.Trim());
        var folder = WindowsPath.GetDirectoryName(path);
        var extension = WindowsPath.GetExtension(path);
        LaunchTarget? launch = extension.ToLowerInvariant() switch
        {
            // Verknüpfungen öffnet die Shell; ihr Ziel und damit der Spielordner sind hier unbekannt.
            ShortcutExtension => LaunchTarget.ForUri(path),
            ExecutableExtension => LaunchTarget.ForExecutable(path, CommandLine.Split(manual.Arguments), folder),
            _ => null,
        };
        if (launch is null) return null;

        return new GameEntry
        {
            Id = GameEntry.MakeId(Source, manual.Id),
            Title = string.IsNullOrWhiteSpace(manual.Title) ? WindowsPath.GetFileNameWithoutExtension(path) : manual.Title.Trim(),
            Source = Source,
            Launch = launch,
            InstallDirectory = launch.Kind == LaunchKind.Executable && folder is not null && !IsSharedFolder(folder) ? folder : null,
            CoverPath = string.IsNullOrWhiteSpace(manual.CoverPath) ? null : manual.CoverPath,
        };
    }

    /// <summary>
    /// Ordner, in denen auch Windows, Launcher oder andere Spiele liegen. Als Spielordner zählte dort jeder fremde Prozess
    /// zum Spiel, und „Spiel beenden“ träfe ihn; dann verfolgt die Sitzung nur den gestarteten Prozess.
    /// </summary>
    private bool IsSharedFolder(string folder)
    {
        if (WindowsPath.GetDirectoryName(folder) is null) return true;
        if (WindowsPath.IsSameOrUnder(folder, _folders.WindowsDirectory)) return true;
        string?[] shared =
        [
            _folders.ProgramFiles, _folders.ProgramFilesX86, _folders.ProgramData, _folders.LocalAppData, _folders.RoamingAppData,
            _folders.UserProfile, _folders.Desktop, WindowsPath.Combine(_folders.UserProfile, "Downloads"),
            SteamScanner.FindSteamDirectory(_registry),
        ];
        return shared.Any(known => !string.IsNullOrWhiteSpace(known) && WindowsPath.IsSameOrUnder(known, folder));
    }
}
