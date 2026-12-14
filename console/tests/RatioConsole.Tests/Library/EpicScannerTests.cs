using RatioConsole.Core.Library;
using RatioConsole.Core.Library.Scanners;

namespace RatioConsole.Tests.Library;

public class EpicScannerTests
{
    private const string ManifestDir = @"C:\ProgramData\Epic\EpicGamesLauncher\Data\Manifests";

    [Fact]
    public void Epic_ReadsItemManifests()
    {
        var games = CreateScanner().ScanAll(out _);

        var rocketLeague = games.Find("epic:sugar");
        Assert.Equal("Rocket League®", rocketLeague.Title);
        Assert.Equal(GameSource.Epic, rocketLeague.Source);
        Assert.Equal(@"D:\Epic Games\rocketleague", rocketLeague.InstallDirectory);
        Assert.Equal(
            LaunchTarget.ForUri("com.epicgames.launcher://apps/9773aa1aa54f4f7b80e44bef04986cea%3A530145df28a24424923f5828cc9031a1%3ASugar?action=launch&silent=true"),
            rocketLeague.Launch);
        Assert.Equal(@"C:\Program Files\Epic Games\Fortnite", games.Find("epic:fortnite").InstallDirectory);
    }

    [Fact]
    public void Epic_SkipsEngineAndIncomplete()
    {
        var games = CreateScanner().ScanAll(out var problems);

        Assert.Equal(["epic:fortnite", "epic:sugar"], games.Select(g => g.Id).Order());
        Assert.Contains("0F0F0F0F0F0F0F0F0F0F0F0F0F0F0F0F.item", Assert.Single(problems).Message);
    }

    [Fact]
    public void Epic_EscapesLaunchUriParts()
    {
        const string manifest = """
            { "AppName": "Odd&Name", "DisplayName": "Odd", "CatalogNamespace": "ns/x", "CatalogItemId": "id?1",
              "AppCategories": ["games"], "bIsIncompleteInstall": false, "InstallLocation": "C:/Games/Odd/" }
            """;
        var files = new FakeFileSystem().AddFile($@"{ManifestDir}\odd.item", manifest);

        var game = Assert.Single(new EpicScanner(files, TestFolders.Windows).ScanAll(out _));

        Assert.Equal("com.epicgames.launcher://apps/ns%2Fx%3Aid%3F1%3AOdd%26Name?action=launch&silent=true", game.Launch.Target);
        Assert.Equal(@"C:\Games\Odd", game.InstallDirectory);
    }

    private static EpicScanner CreateScanner()
    {
        var files = new FakeFileSystem();
        foreach (var sample in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "Samples", "Epic")))
            files.AddFile($@"{ManifestDir}\{Path.GetFileName(sample)}", File.ReadAllText(sample));
        return new EpicScanner(files, TestFolders.Windows);
    }
}
