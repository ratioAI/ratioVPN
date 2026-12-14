using System.Text.RegularExpressions;
using System.Xml.Linq;
using RatioConsole.Core.Library.Formats;

namespace RatioConsole.Core.Library.Scanners;

/// <summary>
/// Spiele aus dem Microsoft Store und der Xbox-App. Ein Paket gilt als Spiel, wenn es eine MicrosoftGame.config hat;
/// normale Store-Apps haben keine.
/// </summary>
public sealed partial class XboxScanner : ILibraryScanner
{
    private const string GameConfigFile = "MicrosoftGame.config";
    private const string ManifestFile = "AppxManifest.xml";
    /// <summary>Verweis auf eine Ressourcendatei statt eines Namens; ohne WinRT nicht auflösbar.</summary>
    private const string ResourcePrefix = "ms-resource:";

    private readonly IFileSystemReader _files;
    private readonly IPackageSource _packages;

    public XboxScanner(IFileSystemReader files, IPackageSource packages)
    {
        _files = files;
        _packages = packages;
    }

    public GameSource Source => GameSource.Xbox;

    public IEnumerable<GameEntry> Scan(ICollection<ScanProblem> problems)
    {
        var games = new List<GameEntry>();
        foreach (var package in _packages.GetPackages())
        {
            // Minecraft hat eigene Einträge mit passenderem Namen und Start.
            if (MinecraftScanner.IsMinecraftPackage(package.FamilyName)) continue;
            var installDir = WindowsPath.Normalize(package.InstallLocation);
            var config = WindowsPath.Combine(installDir, GameConfigFile);
            if (!_files.FileExists(config)) continue;

            try
            {
                games.Add(ReadGame(package.FamilyName, installDir, config));
            }
            catch (Exception ex) when (ScanProblem.IsReadFailure(ex))
            {
                problems.Add(new ScanProblem(Source, $"{package.FamilyName}: {ex.Message}"));
            }
        }
        return games;
    }

    private GameEntry ReadGame(string familyName, string installDir, string configPath)
    {
        var manifest = SafeXml.Parse(_files.ReadAllText(WindowsPath.Combine(installDir, ManifestFile)));
        var appId = SafeXml.FirstElement(manifest, "Application")?.Attribute("Id")?.Value;
        if (appId is null || !AppId().IsMatch(appId)) throw new FormatException($"{ManifestFile} ohne gültige Application-Id.");

        var config = SafeXml.Parse(_files.ReadAllText(configPath));
        return new GameEntry
        {
            Id = GameEntry.MakeId(Source, familyName),
            Title = ReadTitle(config, manifest) ?? familyName.Split('_')[0],
            Source = Source,
            Launch = LaunchTarget.ForPackagedApp($"{familyName}!{appId}"),
            InstallDirectory = installDir,
        };
    }

    private static string? ReadTitle(XDocument config, XDocument manifest) =>
        Readable(SafeXml.FirstElement(config, "ShellVisuals")?.Attribute("DefaultDisplayName")?.Value)
        ?? Readable(SafeXml.FirstElement(manifest, "DisplayName")?.Value);

    private static string? Readable(string? name)
    {
        var clean = ScanInput.Clean(name);
        return clean is null || clean.StartsWith(ResourcePrefix, StringComparison.OrdinalIgnoreCase) ? null : clean;
    }

    [GeneratedRegex(@"^[A-Za-z0-9._\-]+$")]
    private static partial Regex AppId();
}
