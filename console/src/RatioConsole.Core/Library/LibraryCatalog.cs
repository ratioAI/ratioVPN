using RatioConsole.Core.Settings;

namespace RatioConsole.Core.Library;

public sealed record CatalogResult(IReadOnlyList<GameEntry> Games, IReadOnlyList<ScanProblem> Problems);

/// <summary>Führt alle eingeschalteten Scanner aus und baut daraus eine sortierte Liste ohne doppelte Einträge.</summary>
public static class LibraryCatalog
{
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

        var unique = games
            .DistinctBy(game => game.Id, StringComparer.OrdinalIgnoreCase)
            .OrderBy(game => game.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        return new CatalogResult(unique, problems);
    }
}
