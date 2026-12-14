using RatioConsole.Core.Library;
using RatioConsole.Core.Library.Scanners;
using RatioConsole.Core.Settings;

namespace RatioConsole.Tests.Library;

/// <summary>Riot, Xbox/Microsoft Store, Minecraft und die festen Programme.</summary>
public class PackageScannerTests
{
    private const string RiotData = @"C:\ProgramData\Riot Games";
    private const string RiotClient = @"C:\Riot Games\Riot Client\RiotClientServices.exe";
    private const string ForzaFamily = "Microsoft.624F8B84B80_8wekyb3d8bbwe";
    private const string ForzaDir = @"C:\XboxGames\Forza Horizon 5\Content";
    private const string MinecraftLauncherFamily = "Microsoft.4297127D64EC6_8wekyb3d8bbwe";
    private const string BedrockFamily = "Microsoft.MinecraftUWP_8wekyb3d8bbwe";

    /// <summary>Java Edition läuft als javaw.exe aus diesen Ordnern, nicht aus dem Ordner des Launchers.</summary>
    private static readonly string[] JavaRuntimes =
    [
        @"C:\Users\Konsole\AppData\Local\Packages\Microsoft.4297127D64EC6_8wekyb3d8bbwe\LocalCache\Local\runtime",
        @"C:\Users\Konsole\AppData\Roaming\.minecraft\runtime",
    ];

    [Fact]
    public void Riot_ProductsFromYaml()
    {
        var files = RiotFiles()
            .AddDirectory(@"C:\Riot Games\League of Legends")
            .AddDirectory(@"D:\Riot Games\VALORANT\live")
            .AddDirectory(@"C:\Riot Games\LoR")
            .AddDirectory(@"C:\Riot Games\Lion")
            .AddFile($@"{RiotData}\Metadata\lion.live\lion.live.product_settings.yaml", "product_install_full_path: \"C:/Riot Games/Lion\"\n")
            .AddFile($@"{RiotData}\Metadata\bad name.live\bad name.live.product_settings.yaml", "product_install_full_path: \"C:/Riot Games/LoR\"\n");

        var games = new RiotScanner(files, TestFolders.Windows).ScanAll(out var problems);

        Assert.Contains("bad name", Assert.Single(problems).Message);
        Assert.Equal(["riot:bacon", "riot:league_of_legends", "riot:lion", "riot:valorant"], games.Select(g => g.Id).Order());
        var league = games.Find("riot:league_of_legends");
        Assert.Equal("League of Legends", league.Title);
        Assert.Equal(GameSource.Riot, league.Source);
        Assert.Equal(LaunchKind.Executable, league.Launch.Kind);
        Assert.Equal(RiotClient, league.Launch.Target);
        Assert.Equal(["--launch-product=league_of_legends", "--launch-patchline=live"], league.Launch.Arguments);
        Assert.Equal(@"C:\Riot Games\League of Legends", league.InstallDirectory);
        Assert.Equal("VALORANT", games.Find("riot:valorant").Title);
        Assert.Equal(@"D:\Riot Games\VALORANT\live", games.Find("riot:valorant").InstallDirectory);
        Assert.Equal("Legends of Runeterra", games.Find("riot:bacon").Title);
        Assert.Equal("Lion", games.Find("riot:lion").Title);
    }

    [Fact]
    public void Riot_SkipsProductsWithoutInstallFolder()
    {
        Assert.Empty(new RiotScanner(RiotFiles(), TestFolders.Windows).ScanAll(out var problems));
        Assert.Empty(problems);
    }

    [Fact]
    public void Riot_MissingClientReported()
    {
        var files = new FakeFileSystem()
            .AddSample($@"{RiotData}\RiotClientInstalls.json", "Riot/RiotClientInstalls.json")
            .AddSample($@"{RiotData}\Metadata\valorant.live\valorant.live.product_settings.yaml", "Riot/valorant.live.product_settings.yaml")
            .AddDirectory(@"D:\Riot Games\VALORANT\live");

        Assert.Empty(new RiotScanner(files, TestFolders.Windows).ScanAll(out var problems));
        Assert.Single(problems);
    }

    [Fact]
    public void Xbox_MicrosoftGameConfigAndAppId()
    {
        const string hiFiDir = @"C:\XboxGames\Hi-Fi RUSH\Content";
        var files = new FakeFileSystem()
            .AddSample($@"{ForzaDir}\MicrosoftGame.config", "Xbox/MicrosoftGame.config")
            .AddSample($@"{ForzaDir}\AppxManifest.xml", "Xbox/AppxManifest.xml")
            .AddFile($@"{hiFiDir}\MicrosoftGame.config", "<Game><ShellVisuals DefaultDisplayName=\"ms-resource:GameDisplayName\"/></Game>")
            .AddFile($@"{hiFiDir}\AppxManifest.xml",
                "<Package xmlns=\"http://schemas.microsoft.com/appx/manifest/foundation/windows10\"><Properties><DisplayName>Hi-Fi RUSH</DisplayName></Properties>" +
                "<Applications><Application Id=\"HiFiRush\"/><Application Id=\"Zweite\"/></Applications></Package>")
            .AddFile(@"C:\Program Files\WindowsApps\Microsoft.WindowsCalculator_11.2409.0.0_x64__8wekyb3d8bbwe\AppxManifest.xml", "<Package/>")
            .AddFile(@"C:\XboxGames\Minecraft for Windows\Content\MicrosoftGame.config", "<Game/>");
        var packages = new FakePackageSource(
            new InstalledPackage(ForzaFamily, ForzaDir),
            new InstalledPackage("TangoGameworks.HiFiRush_8wekyb3d8bbwe", hiFiDir),
            new InstalledPackage("Microsoft.WindowsCalculator_8wekyb3d8bbwe", @"C:\Program Files\WindowsApps\Microsoft.WindowsCalculator_11.2409.0.0_x64__8wekyb3d8bbwe"),
            new InstalledPackage(BedrockFamily, @"C:\XboxGames\Minecraft for Windows\Content"));

        var games = new XboxScanner(files, packages).ScanAll(out var problems);

        Assert.Empty(problems);
        Assert.Equal(2, games.Count);
        var forza = games.Find("xbox:microsoft.624f8b84b80_8wekyb3d8bbwe");
        Assert.Equal("Forza Horizon 5", forza.Title);
        Assert.Equal(GameSource.Xbox, forza.Source);
        Assert.Equal(LaunchTarget.ForPackagedApp($"{ForzaFamily}!Game"), forza.Launch);
        Assert.Equal(ForzaDir, forza.InstallDirectory);
        var hiFi = games.Find("xbox:tangogameworks.hifirush_8wekyb3d8bbwe");
        Assert.Equal("Hi-Fi RUSH", hiFi.Title);
        Assert.Equal(@"shell:AppsFolder\TangoGameworks.HiFiRush_8wekyb3d8bbwe!HiFiRush", hiFi.Launch.Target);
    }

    [Fact]
    public void Xbox_ManifestWithDtdReported()
    {
        const string dir = @"C:\XboxGames\Boese\Content";
        var files = new FakeFileSystem()
            .AddSample($@"{dir}\MicrosoftGame.config", "Xbox/MicrosoftGame.config")
            .AddFile($@"{dir}\AppxManifest.xml", "<!DOCTYPE Package SYSTEM \"http://example.invalid/x.dtd\"><Package><Applications><Application Id=\"A\"/></Applications></Package>");

        Assert.Empty(new XboxScanner(files, new FakePackageSource(new InstalledPackage("Boese_1234", dir))).ScanAll(out var problems));
        Assert.Single(problems);
    }

    [Fact]
    public void Minecraft_OnlyExistingEntries()
    {
        var files = new FakeFileSystem().AddFile(@"C:\Users\Konsole\AppData\Local\Programs\lunarclient\Lunar Client.exe");
        var packages = new FakePackageSource(new InstalledPackage(MinecraftLauncherFamily, @"C:\Program Files\WindowsApps\Microsoft.4297127D64EC6_2.1.3.0_x64__8wekyb3d8bbwe"));
        var settings = new LibrarySettings { RatioLauncherPath = @"D:\Ratio\RatioLauncher.exe" };

        var games = new MinecraftScanner(files, packages, TestFolders.Windows, settings).ScanAll(out var problems);

        Assert.Equal(["minecraft:launcher", "minecraft:lunar-client"], games.Select(g => g.Id).Order());
        var launcher = games.Find("minecraft:launcher");
        Assert.Equal(GameSource.Minecraft, launcher.Source);
        Assert.Equal(LaunchTarget.ForPackagedApp($"{MinecraftLauncherFamily}!Minecraft"), launcher.Launch);
        Assert.Equal(JavaRuntimes, launcher.TrackedDirectories);
        var lunar = games.Find("minecraft:lunar-client");
        Assert.Equal("Lunar Client", lunar.Title);
        Assert.Equal(@"C:\Users\Konsole\AppData\Local\Programs\lunarclient", lunar.InstallDirectory);
        Assert.Equal([@"C:\Users\Konsole\.lunarclient"], lunar.TrackedDirectories);
        Assert.Contains(@"D:\Ratio\RatioLauncher.exe", Assert.Single(problems).Message);
    }

    [Fact]
    public void Minecraft_LegacyLauncherBedrockAndRatioLauncher()
    {
        var files = new FakeFileSystem()
            .AddFile(@"C:\Program Files (x86)\Minecraft Launcher\MinecraftLauncher.exe")
            .AddFile(@"D:\Ratio\RatioLauncher.exe");
        var packages = new FakePackageSource(new InstalledPackage(BedrockFamily, @"C:\XboxGames\Minecraft for Windows\Content"));
        var settings = new LibrarySettings { RatioLauncherPath = "D:/Ratio/RatioLauncher.exe" };

        var games = new MinecraftScanner(files, packages, TestFolders.Windows, settings).ScanAll(out var problems);

        Assert.Empty(problems);
        Assert.Equal(["minecraft:bedrock", "minecraft:launcher", "minecraft:ratio-launcher"], games.Select(g => g.Id).Order());
        Assert.Equal(JavaRuntimes, games.Find("minecraft:launcher").TrackedDirectories);
        Assert.Empty(games.Find("minecraft:bedrock").TrackedDirectories);
        Assert.Equal(LaunchTarget.ForPackagedApp($"{BedrockFamily}!App"), games.Find("minecraft:bedrock").Launch);
        Assert.Equal(@"C:\Program Files (x86)\Minecraft Launcher\MinecraftLauncher.exe", games.Find("minecraft:launcher").Launch.Target);
        var ratio = games.Find("minecraft:ratio-launcher");
        Assert.Equal("Ratio Launcher", ratio.Title);
        Assert.Equal(@"D:\Ratio\RatioLauncher.exe", ratio.Launch.Target);
        Assert.Equal(@"D:\Ratio", ratio.Launch.WorkingDirectory);
    }

    [Fact]
    public void Extras_OnlyInstalledProgramsWithMediaFolder()
    {
        var files = new FakeFileSystem()
            .AddFile(@"C:\Program Files\Moonlight Game Streaming\Moonlight.exe")
            .AddFile(@"C:\Program Files\mpv\mpv.exe");
        var settings = new LibrarySettings { MediaFolder = @"D:\Medien" };

        var games = new ExtrasScanner(files, TestFolders.Windows, settings).ScanAll(out var problems);

        Assert.Empty(problems);
        Assert.Equal(["extra:moonlight", "extra:mpv"], games.Select(g => g.Id).Order());
        Assert.All(games, g => Assert.Equal(GameSource.Extra, g.Source));
        Assert.Equal("Haupt-PC", games.Find("extra:moonlight").Title);
        Assert.Empty(games.Find("extra:moonlight").Launch.Arguments);
        var media = games.Find("extra:mpv");
        Assert.Equal("Medien", media.Title);
        Assert.Equal([@"D:\Medien"], media.Launch.Arguments);
    }

    [Fact]
    public void Extras_JellyfinWithoutMediaFolderArgument()
    {
        var files = new FakeFileSystem()
            .AddFile(@"C:\Program Files\Jellyfin\Jellyfin Media Player\JellyfinMediaPlayer.exe")
            .AddFile(@"C:\Program Files\mpv\mpv.exe");

        var games = new ExtrasScanner(files, TestFolders.Windows, new LibrarySettings()).ScanAll(out _);

        Assert.Equal("Jellyfin", games.Find("extra:jellyfin").Title);
        Assert.Empty(games.Find("extra:mpv").Launch.Arguments);
    }

    private static FakeFileSystem RiotFiles()
    {
        var files = new FakeFileSystem()
            .AddSample($@"{RiotData}\RiotClientInstalls.json", "Riot/RiotClientInstalls.json")
            .AddFile(RiotClient);
        foreach (var product in new[] { "league_of_legends", "valorant", "bacon" })
            files.AddSample($@"{RiotData}\Metadata\{product}.live\{product}.live.product_settings.yaml", $"Riot/{product}.live.product_settings.yaml");
        return files;
    }
}
