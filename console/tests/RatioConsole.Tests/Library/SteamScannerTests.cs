using System.Text.RegularExpressions;
using RatioConsole.Core.Library;
using RatioConsole.Core.Library.Scanners;

namespace RatioConsole.Tests.Library;

public partial class SteamScannerTests
{
    private const string SteamDir = @"C:\Program Files (x86)\Steam";
    private const string SecondLibrary = @"D:\Zusätzliche Spiele\SteamLibrary";

    private static readonly string[] MainLibraryManifests =
    [
        "appmanifest_570.acf", "appmanifest_292030.acf", "appmanifest_1086940.acf", "appmanifest_228980.acf",
        "appmanifest_1493710.acf", "appmanifest_1628350.acf", "appmanifest_250820.acf",
    ];

    private static readonly string[] SecondLibraryManifests =
        ["appmanifest_587620.acf", "appmanifest_1145360.acf", "appmanifest_1172470.acf"];

    [Fact]
    public void Steam_MultipleLibraries_EscapedPaths()
    {
        var games = CreateScanner(WithAllLibraries()).ScanAll(out var problems);

        Assert.Equal(["steam:1145360", "steam:292030", "steam:570", "steam:587620"], games.Select(g => g.Id).Order());
        var okami = games.Find("steam:587620");
        Assert.Equal("Ōkami HD", okami.Title);
        Assert.Equal(GameSource.Steam, okami.Source);
        Assert.Equal(@"D:\Zusätzliche Spiele\SteamLibrary\steamapps\common\Okami", okami.InstallDirectory);
        Assert.Equal("587620", okami.SteamAppId);
        Assert.Equal(LaunchTarget.ForUri("steam://rungameid/587620"), okami.Launch);
        Assert.Equal(@"C:\Program Files (x86)\Steam\steamapps\common\dota 2 beta", games.Find("steam:570").InstallDirectory);

        var problem = Assert.Single(problems);
        Assert.Equal(GameSource.Steam, problem.Source);
        Assert.Contains("appmanifest_1172470.acf", problem.Message);
    }

    [Fact]
    public void Steam_SkipsTools()
    {
        var games = CreateScanner(WithAllLibraries()).ScanAll(out _);

        Assert.DoesNotContain(games, g => g.Id is "steam:228980" or "steam:1493710" or "steam:1628350" or "steam:250820");
    }

    [Fact]
    public void Steam_SkipsIncompleteInstall()
    {
        var games = CreateScanner(WithAllLibraries()).ScanAll(out _);

        Assert.DoesNotContain(games, g => g.Id == "steam:1086940");
        Assert.Equal("The Witcher 3: Wild Hunt", games.Find("steam:292030").Title);
    }

    [Fact]
    public void Steam_WithoutLibraryFoldersScansSteamDirectoryOnly()
    {
        var files = new FakeFileSystem();
        AddManifests(files, SteamDir, MainLibraryManifests);
        AddManifests(files, SecondLibrary, SecondLibraryManifests);

        var games = CreateScanner(files).ScanAll(out var problems);

        Assert.Equal(["steam:292030", "steam:570"], games.Select(g => g.Id).Order());
        Assert.Empty(problems);
    }

    [Fact]
    public void Steam_BrokenLibraryFoldersFallsBackToSteamDirectory()
    {
        var files = new FakeFileSystem().AddFile($@"{SteamDir}\steamapps\libraryfolders.vdf", "\"libraryfolders\" {");
        AddManifests(files, SteamDir, MainLibraryManifests);

        var games = CreateScanner(files).ScanAll(out var problems);

        Assert.Equal(2, games.Count);
        Assert.Contains("libraryfolders.vdf", Assert.Single(problems).Message);
    }

    [Fact]
    public void Steam_RejectsInstallDirOutsideLibrary()
    {
        var manifest = Samples.Read("Steam/appmanifest_570.acf").Replace("\"dota 2 beta\"", "\"..\\\\..\\\\Windows\"");
        var files = new FakeFileSystem().AddFile($@"{SteamDir}\steamapps\appmanifest_570.acf", manifest);

        var games = CreateScanner(files).ScanAll(out var problems);

        Assert.Empty(games);
        Assert.Single(problems);
    }

    [Fact]
    public void Steam_NotInstalledGivesNothing()
    {
        var scanner = new SteamScanner(new FakeFileSystem(), new FakeRegistry());

        Assert.Empty(scanner.ScanAll(out var problems));
        Assert.Empty(problems);
    }

    [Fact]
    public void Steam_SkipsManifestsWithoutGameFolder()
    {
        var soundtrack = Samples.Read("Steam/appmanifest_1145360.acf")
            .Replace("\"1145360\"", "\"1340480\"").Replace("\"Hades\"", "\"Hades Original Soundtrack\"");
        var files = new FakeFileSystem()
            .AddFile($@"{SteamDir}\steamapps\appmanifest_1340480.acf", soundtrack)
            .AddDirectory($@"{SteamDir}\steamapps\music\Hades Original Soundtrack");
        AddManifests(files, SteamDir, ["appmanifest_570.acf"], withGameFolders: false);

        var games = CreateScanner(files).ScanAll(out var problems);

        Assert.Empty(games);
        Assert.Empty(problems);
    }

    private static FakeFileSystem WithAllLibraries()
    {
        var files = new FakeFileSystem().AddSample($@"{SteamDir}\steamapps\libraryfolders.vdf", "Steam/libraryfolders.vdf");
        AddManifests(files, SteamDir, MainLibraryManifests);
        AddManifests(files, SecondLibrary, SecondLibraryManifests);
        return files;
    }

    private static void AddManifests(FakeFileSystem files, string library, IEnumerable<string> names, bool withGameFolders = true)
    {
        foreach (var name in names)
        {
            var manifest = Samples.Read($"Steam/{name}");
            files.AddFile($@"{library}\steamapps\{name}", manifest);
            if (withGameFolders && InstallDir().Match(manifest) is { Success: true } match)
                files.AddDirectory($@"{library}\steamapps\common\{match.Groups[1].Value}");
        }
    }

    [GeneratedRegex("\"installdir\"\\s+\"([^\"]+)\"")]
    private static partial Regex InstallDir();

    private static SteamScanner CreateScanner(FakeFileSystem files)
    {
        var registry = new FakeRegistry().AddKey(RegistryRoot.CurrentUser, @"Software\Valve\Steam",
            ("SteamPath", "c:/program files (x86)/steam"), ("Language", "german"));
        return new SteamScanner(files, registry);
    }
}
