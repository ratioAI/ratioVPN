using RatioConsole.Core.Library.Formats;

namespace RatioConsole.Core.Library.Scanners;

/// <summary>Spiele der EA app: Uninstall-Einträge von Electronic Arts, gestartet über die Offer-ID.</summary>
public sealed class EaAppScanner : ILibraryScanner
{
    private const string Publisher = "Electronic Arts";
    private const string LauncherName = "EA app";

    private readonly IFileSystemReader _files;
    private readonly IRegistryReader _registry;

    public EaAppScanner(IFileSystemReader files, IRegistryReader registry)
    {
        _files = files;
        _registry = registry;
    }

    public GameSource Source => GameSource.EaApp;

    public IEnumerable<GameEntry> Scan(ICollection<ScanProblem> problems)
    {
        var games = new List<GameEntry>();
        foreach (var entry in UninstallEntries.ByPublisher(_registry, Publisher))
        {
            if (entry.DisplayName is null || entry.InstallLocation is null) continue;
            if (string.Equals(entry.DisplayName, LauncherName, StringComparison.OrdinalIgnoreCase)) continue;
            var installDir = WindowsPath.Normalize(entry.InstallLocation);
            if (!_files.DirectoryExists(installDir)) continue;

            try
            {
                if (ReadOfferId(installDir) is { } offerId)
                    games.Add(CreateEntry(entry.DisplayName, installDir, offerId));
                else
                    problems.Add(new ScanProblem(Source, $"„{entry.DisplayName}“: keine Offer-ID in __Installer\\installerdata.xml."));
            }
            catch (Exception ex) when (ScanProblem.IsReadFailure(ex))
            {
                problems.Add(new ScanProblem(Source, $"„{entry.DisplayName}“: {ex.Message}"));
            }
        }
        return games;
    }

    private string? ReadOfferId(string installDir)
    {
        var file = WindowsPath.Combine(installDir, "__Installer", "installerdata.xml");
        if (!_files.FileExists(file)) return null;
        var contentId = SafeXml.FirstElement(SafeXml.Parse(_files.ReadAllText(file)), "contentID");
        return ScanInput.Clean(contentId?.Value);
    }

    private GameEntry CreateEntry(string title, string installDir, string offerId) => new()
    {
        Id = GameEntry.MakeId(Source, offerId),
        Title = title,
        Source = Source,
        Launch = LaunchTarget.ForUri($"origin2://game/launch?offerIds={Uri.EscapeDataString(offerId)}&autoDownload=1"),
        InstallDirectory = installDir,
    };
}
