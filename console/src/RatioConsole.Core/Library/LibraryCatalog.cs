using RatioConsole.Core.Settings;

namespace RatioConsole.Core.Library;

public sealed record CatalogResult(IReadOnlyList<GameEntry> Games, IReadOnlyList<ScanProblem> Problems);

/// <summary>Führt alle eingeschalteten Scanner aus und baut daraus eine sortierte Liste ohne doppelte Einträge.</summary>
public static class LibraryCatalog
{
    /// <summary>Läden, in denen Spiele gekauft werden; ihr Eintrag startet das Spiel so, wie es gekauft wurde.</summary>
    private static readonly GameSource[] StoreSources = [GameSource.Steam, GameSource.Epic, GameSource.Gog];

    /// <summary>Launcher der Herausgeber, die bei einem Laden gekaufte Spiele oft noch einmal eintragen.</summary>
    private static readonly GameSource[] PublisherSources = [GameSource.EaApp, GameSource.Ubisoft, GameSource.BattleNet];

    public static CatalogResult Scan(IEnumerable<ILibraryScanner> scanners, LibrarySettings settings)
    {
        var games = new List<GameEntry>();
        var problems = new List<ScanProblem>();
        foreach (var scanner in scanners)
        {
            if (!settings.IsEnabled(scanner.Source)) continue;
            try
            {
                games.AddRange(scanner.Scan(problems).ToList());
            }
            catch (Exception ex) when (ScanProblem.IsReadFailure(ex))
            {
                // Eine Quelle mit kaputten Daten kostet nur ihre eigenen Spiele; Programmierfehler fliegen weiter.
                problems.Add(new ScanProblem(scanner.Source, $"Quelle übersprungen: {ex.Message}"));
            }
        }

        var unique = WithoutPublisherCopies(games)
            .DistinctBy(game => game.Id, StringComparer.OrdinalIgnoreCase)
            .OrderBy(game => game.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        return new CatalogResult(unique, problems);
    }

    /// <summary>Liegt ein Spiel eines Herausgeber-Launchers im selben Ordner wie eines aus einem Laden, bleibt nur der Laden.</summary>
    private static IEnumerable<GameEntry> WithoutPublisherCopies(IReadOnlyList<GameEntry> games)
    {
        var storeFolders = games
            .Where(game => StoreSources.Contains(game.Source) && game.InstallDirectory is not null)
            .Select(game => WindowsPath.Normalize(game.InstallDirectory!))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return games.Where(game => !PublisherSources.Contains(game.Source) || game.InstallDirectory is not { } folder ||
            !storeFolders.Contains(WindowsPath.Normalize(folder)));
    }
}
