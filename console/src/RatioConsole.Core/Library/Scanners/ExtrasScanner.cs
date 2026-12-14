using RatioConsole.Core.Settings;

namespace RatioConsole.Core.Library.Scanners;

/// <summary>Feste Programme neben den Spielen: Moonlight zum Haupt-PC, mpv für Medien und Jellyfin.</summary>
public sealed class ExtrasScanner : ILibraryScanner
{
    private readonly IFileSystemReader _files;
    private readonly SystemFolders _folders;
    private readonly LibrarySettings _settings;

    public ExtrasScanner(IFileSystemReader files, SystemFolders folders, LibrarySettings settings)
    {
        _files = files;
        _folders = folders;
        _settings = settings;
    }

    public GameSource Source => GameSource.Extra;

    public IEnumerable<GameEntry> Scan(ICollection<ScanProblem> problems)
    {
        var programFiles = _folders.ProgramFiles;
        var mediaFolder = ScanInput.Clean(_settings.MediaFolder);
        GameEntry?[] candidates =
        [
            FixedProgram.Find(_files, Source, "moonlight", "Haupt-PC",
                WindowsPath.Combine(programFiles, "Moonlight Game Streaming", "Moonlight.exe")),
            FixedProgram.Find(_files, Source, "mpv", "Medien", WindowsPath.Combine(programFiles, "mpv", "mpv.exe"),
                mediaFolder is null ? [] : [mediaFolder]),
            FixedProgram.Find(_files, Source, "jellyfin", "Jellyfin",
                WindowsPath.Combine(programFiles, "Jellyfin", "Jellyfin Media Player", "JellyfinMediaPlayer.exe")),
        ];
        return candidates.OfType<GameEntry>().ToList();
    }
}
