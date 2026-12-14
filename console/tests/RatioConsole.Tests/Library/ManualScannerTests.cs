using RatioConsole.Core.Library;
using RatioConsole.Core.Library.Scanners;
using RatioConsole.Core.Settings;

namespace RatioConsole.Tests.Library;

public class ManualScannerTests
{
    [Fact]
    public void Manual_LnkAndExe()
    {
        var files = new FakeFileSystem()
            .AddFile(@"C:\Users\Konsole\Desktop\Schlier Party.lnk")
            .AddFile(@"D:\Spiele\Retro\RetroArch\retroarch.exe");
        var settings = new LibrarySettings
        {
            ManualGames =
            [
                new ManualGame { Id = "a1", Title = "Schlier Party", Path = @"C:\Users\Konsole\Desktop\Schlier Party.lnk" },
                new ManualGame
                {
                    Id = "b2", Title = "", Path = "D:/Spiele/Retro/RetroArch/retroarch.exe",
                    Arguments = "-f --config \"D:\\Spiele\\Retro\\Mein Setup.cfg\"", CoverPath = @"D:\Cover\retro.png",
                },
            ],
        };

        var games = CreateScanner(files, settings).ScanAll(out var problems);

        Assert.Empty(problems);
        var party = games.Find("manual:a1");
        Assert.Equal(GameSource.Manual, party.Source);
        Assert.Equal(LaunchTarget.ForUri(@"C:\Users\Konsole\Desktop\Schlier Party.lnk"), party.Launch);
        Assert.Null(party.InstallDirectory);

        var retro = games.Find("manual:b2");
        Assert.Equal("retroarch", retro.Title);
        Assert.Equal(LaunchKind.Executable, retro.Launch.Kind);
        Assert.Equal(@"D:\Spiele\Retro\RetroArch\retroarch.exe", retro.Launch.Target);
        Assert.Equal(["-f", "--config", @"D:\Spiele\Retro\Mein Setup.cfg"], retro.Launch.Arguments);
        Assert.Equal(@"D:\Spiele\Retro\RetroArch", retro.Launch.WorkingDirectory);
        Assert.Equal(@"D:\Spiele\Retro\RetroArch", retro.InstallDirectory);
        Assert.Equal(@"D:\Cover\retro.png", retro.CoverPath);
    }

    [Fact]
    public void Manual_MissingFileStillListedButReported()
    {
        var settings = new LibrarySettings
        {
            ManualGames = [new ManualGame { Id = "c3", Title = "USB-Spiel", Path = @"F:\Spiele\usb.exe" }],
        };

        var games = CreateScanner(new FakeFileSystem(), settings).ScanAll(out var problems);

        Assert.Equal("USB-Spiel", Assert.Single(games).Title);
        Assert.Contains(@"F:\Spiele\usb.exe", Assert.Single(problems).Message);
    }

    [Fact]
    public void Manual_UnsupportedEntriesSkippedAndReported()
    {
        var settings = new LibrarySettings
        {
            ManualGames =
            [
                new ManualGame { Id = "d4", Title = "Skript", Path = @"C:\Tools\start.bat" },
                new ManualGame { Id = "e5", Title = "Leer", Path = " " },
            ],
        };

        var games = CreateScanner(new FakeFileSystem(), settings).ScanAll(out var problems);

        Assert.Empty(games);
        Assert.Equal(2, problems.Count);
    }

    [Theory]
    [InlineData(@"E:\spiel.exe")]
    [InlineData(@"\\nas\spiele\spiel.exe")]
    [InlineData(@"C:\Program Files (x86)\Steam\steam.exe")]
    [InlineData(@"C:\Windows\System32\mspaint.exe")]
    [InlineData(@"C:\Program Files\spiel.exe")]
    [InlineData(@"C:\Users\Konsole\spiel.exe")]
    [InlineData(@"C:\Users\Konsole\Desktop\spiel.exe")]
    [InlineData(@"C:\Users\Konsole\Downloads\spiel.exe")]
    [InlineData(@"C:\Users\Konsole\AppData\Local\spiel.exe")]
    public void Manual_SharedFolderIsNotTheGameFolder(string path)
    {
        var settings = new LibrarySettings { ManualGames = [new ManualGame { Id = "f6", Title = "Spiel", Path = path }] };

        var game = Assert.Single(CreateScanner(new FakeFileSystem().AddFile(path), settings).ScanAll(out _));

        Assert.Null(game.InstallDirectory);
        Assert.Equal(LaunchKind.Executable, game.Launch.Kind);
    }

    [Theory]
    [InlineData(@"C:\Program Files (x86)\Steam\steamapps\common\Celeste\Celeste.exe", @"C:\Program Files (x86)\Steam\steamapps\common\Celeste")]
    [InlineData(@"C:\Program Files\Emulator\emu.exe", @"C:\Program Files\Emulator")]
    [InlineData(@"C:\Users\Konsole\Desktop\Spiele\spiel.exe", @"C:\Users\Konsole\Desktop\Spiele")]
    public void Manual_OwnFolderIsTheGameFolder(string path, string folder)
    {
        var settings = new LibrarySettings { ManualGames = [new ManualGame { Id = "g7", Title = "Spiel", Path = path }] };

        var game = Assert.Single(CreateScanner(new FakeFileSystem().AddFile(path), settings).ScanAll(out _));

        Assert.Equal(folder, game.InstallDirectory);
    }

    private static ManualScanner CreateScanner(FakeFileSystem files, LibrarySettings settings)
    {
        var registry = new FakeRegistry().AddKey(RegistryRoot.CurrentUser, @"Software\Valve\Steam", ("SteamPath", "c:/program files (x86)/steam"));
        return new ManualScanner(files, registry, TestFolders.Windows, settings);
    }
}
