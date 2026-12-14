using System.Text.RegularExpressions;

namespace RatioConsole.Core.Library.Scanners;

/// <summary>Battle.net-Spiele aus den Uninstall-Einträgen von Blizzard, gestartet über ihren Produktcode.</summary>
public sealed partial class BattleNetScanner : ILibraryScanner
{
    private const string Publisher = "Blizzard Entertainment";
    private const string LauncherName = "Battle.net";

    /// <summary>uid aus dem Uninstall-String → Code für battlenet://. Aus öffentlichen Listen, am Konsolen-PC prüfen.</summary>
    private static readonly Dictionary<string, string> ProductCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["prometheus"] = "Pro",
        ["wow"] = "WoW",
        ["wow_classic"] = "WoWC",
        ["fenris"] = "Fen",
        ["diablo3"] = "D3",
        ["osi"] = "OSI",
        ["s2"] = "S2",
        ["s1"] = "S1",
        ["hero"] = "Hero",
        ["hs_beta"] = "WTCG",
        ["w3"] = "W3",
        ["viper"] = "VIPR",
        ["odin"] = "ODIN",
        ["lazarus"] = "LAZR",
        ["zeus"] = "ZEUS",
        ["fore"] = "FORE",
        ["auks"] = "AUKS",
        ["anbs"] = "ANBS",
        ["gryphon"] = "GRY",
        ["rtro"] = "RTRO",
        ["wlby"] = "WLBY",
    };

    private readonly IFileSystemReader _files;
    private readonly IRegistryReader _registry;

    public BattleNetScanner(IFileSystemReader files, IRegistryReader registry)
    {
        _files = files;
        _registry = registry;
    }

    public GameSource Source => GameSource.BattleNet;

    public IEnumerable<GameEntry> Scan(ICollection<ScanProblem> problems)
    {
        var games = new List<GameEntry>();
        foreach (var entry in UninstallEntries.ByPublisher(_registry, Publisher))
        {
            if (entry.DisplayName is null || string.Equals(entry.DisplayName, LauncherName, StringComparison.OrdinalIgnoreCase)) continue;
            var installDir = entry.InstallLocation is null ? null : WindowsPath.Normalize(entry.InstallLocation);
            if (installDir is not null && !_files.DirectoryExists(installDir)) continue;

            var uid = ReadUid(entry.UninstallString);
            if (FindProduct(uid) is not { } product)
            {
                problems.Add(new ScanProblem(Source, $"„{entry.DisplayName}“: kein Produktcode für uid „{uid}“."));
                continue;
            }
            games.Add(new GameEntry
            {
                Id = GameEntry.MakeId(Source, product.Uid),
                Title = entry.DisplayName,
                Source = Source,
                Launch = LaunchTarget.ForUri($"battlenet://{product.Code}"),
                InstallDirectory = installDir,
            });
        }
        return games;
    }

    private static string? ReadUid(string? uninstallString)
    {
        if (uninstallString is null) return null;
        var match = UidArgument().Match(uninstallString);
        return match.Success ? match.Groups["uid"].Value : null;
    }

    /// <summary>Manche Einträge hängen ein Sprachkürzel an die uid (wow_dede); dann zählt die uid davor.</summary>
    private static (string Uid, string Code)? FindProduct(string? uid)
    {
        if (uid is null) return null;
        if (ProductCodes.TryGetValue(uid, out var code)) return (uid.ToLowerInvariant(), code);
        var withoutLocale = LocaleSuffix().Replace(uid, "");
        return ProductCodes.TryGetValue(withoutLocale, out code) ? (withoutLocale.ToLowerInvariant(), code) : null;
    }

    [GeneratedRegex(@"--uid=(?<uid>[A-Za-z0-9_.\-]+)")]
    private static partial Regex UidArgument();

    [GeneratedRegex(@"_[a-z]{4}$", RegexOptions.IgnoreCase)]
    private static partial Regex LocaleSuffix();
}
