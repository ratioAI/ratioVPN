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

        var games = new ManualScanner(files, settings).ScanAll(out var problems);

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

        var games = new ManualScanner(new FakeFileSystem(), settings).ScanAll(out var problems);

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

        var games = new ManualScanner(new FakeFileSystem(), settings).ScanAll(out var problems);

        Assert.Empty(games);
        Assert.Equal(2, problems.Count);
    }
}
