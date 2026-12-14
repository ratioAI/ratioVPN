using RatioConsole.Core.Library;

namespace RatioConsole.Tests.Library;

public class LaunchSessionTests
{
    private const int ConsolePid = 10;
    private const string HadesDir = @"D:\SteamLibrary\steamapps\common\Hades";
    private static readonly DateTimeOffset Launch = new(2026, 12, 14, 20, 0, 0, TimeSpan.FromHours(1));

    private static readonly ProcessInfo Steam = new(100, @"C:\Program Files (x86)\Steam\steam.exe", Launch.AddHours(-2));
    private static readonly ProcessInfo Hades = new(200, @"D:\SteamLibrary\steamapps\common\Hades\x64\Hades.exe", Launch.AddSeconds(3));
    private static readonly ProcessInfo CrashHandler = new(201, @"D:\SteamLibrary\steamapps\common\Hades\CrashHandler.exe", Launch.AddSeconds(4));
    private static readonly ProcessInfo StoreApp = new(300, @"C:\Program Files\WindowsApps\Studio.Spiel_1.0.0.0_x64__abc\Spiel.exe", Launch.AddSeconds(4));

    [Fact]
    public void Launch_TracksInstallDirectoryRightAway()
    {
        var session = new LaunchSession(SteamGame(), null, ConsolePid, Launch);

        Assert.Equal(SessionState.Starting, session.Update([Steam], ConsolePid, At(1)));
        Assert.Equal(SessionState.Running, session.Update([Steam, Hades], Hades.Id, At(3)));
        Assert.Equal(At(3), session.StartedAt);
    }

    [Fact]
    public void Launch_UriWithoutFolderFollowsForegroundAfterFiveSeconds()
    {
        var session = new LaunchSession(StoreGame(), null, ConsolePid, Launch);

        Assert.Equal(SessionState.Starting, session.Update([StoreApp], StoreApp.Id, At(4)));
        Assert.Equal(SessionState.Running, session.Update([StoreApp], StoreApp.Id, At(5)));
        Assert.Equal(SessionState.Running, session.Update([StoreApp], ConsolePid, At(60)));
        Assert.Equal(SessionState.Running, session.Update([], null, At(64)));
        Assert.Equal(SessionState.Ended, session.Update([], null, At(65)));

        Assert.Equal(At(5), session.StartedAt);
    }

    [Fact]
    public void Launch_ConsoleInForegroundIsNeverTracked()
    {
        var session = new LaunchSession(StoreGame(), null, ConsolePid, Launch);

        Assert.Equal(SessionState.Starting, session.Update([StoreApp], ConsolePid, At(5)));
        Assert.Equal(SessionState.Starting, session.Update([StoreApp], ConsolePid, At(30)));
        Assert.Equal(SessionState.Ended, session.Update([StoreApp], ConsolePid, At(60)));

        Assert.Null(session.StartedAt);
    }

    [Fact]
    public void Launch_LaterForegroundCountsWhenConsoleWasStillInFront()
    {
        var session = new LaunchSession(StoreGame(), null, ConsolePid, Launch);

        Assert.Equal(SessionState.Starting, session.Update([], ConsolePid, At(5)));
        Assert.Equal(SessionState.Starting, session.Update([], null, At(6)));
        Assert.Equal(SessionState.Running, session.Update([StoreApp], StoreApp.Id, At(9)));
        Assert.Equal(SessionState.Running, session.Update([StoreApp], ConsolePid, At(20)));
    }

    [Fact]
    public void Launch_StartedProcessCountsOnlyForProgramsWithoutFolder()
    {
        // Riot startet den Client, das Spiel liegt woanders: der langlebige Client darf die Sitzung nicht offen halten.
        var client = new ProcessInfo(400, @"C:\Riot Games\Riot Client\RiotClientServices.exe", Launch);
        var riot = new LaunchSession(Entry(@"C:\Riot Games\VALORANT\live",
            LaunchTarget.ForExecutable(client.Path!, ["--launch-product=valorant", "--launch-patchline=live"], @"C:\Riot Games\Riot Client")),
            client.Id, ConsolePid, Launch);
        Assert.Equal(SessionState.Starting, riot.Update([client], client.Id, At(10)));

        var tool = new ProcessInfo(500, @"C:\Tools\Emulator\emu.exe", Launch);
        var emulator = new LaunchSession(Entry(null, LaunchTarget.ForExecutable(tool.Path!, [], @"C:\Tools\Emulator")), tool.Id, ConsolePid, Launch);
        Assert.Equal(SessionState.Running, emulator.Update([tool], ConsolePid, At(1)));
    }

    [Fact]
    public void Launch_UriProcessIsIgnoredBecauseItIsOftenTheLauncher()
    {
        var session = new LaunchSession(SteamGame(), Steam.Id, ConsolePid, Launch);

        Assert.Equal(SessionState.Starting, session.Update([Steam], ConsolePid, At(10)));
    }

    [Fact]
    public void Launch_StopClosesMatchesButKillsOnlyInsideGameFolder()
    {
        var steamGame = new LaunchSession(SteamGame(), null, ConsolePid, Launch);
        ProcessInfo[] running = [Steam, Hades, CrashHandler];

        Assert.Equal([200, 201], steamGame.ProcessesToClose(running).Select(p => p.Id));
        Assert.Equal([200, 201], steamGame.ProcessesToKill(running).Select(p => p.Id));

        var storeGame = new LaunchSession(StoreGame(), null, ConsolePid, Launch);
        storeGame.Update([StoreApp], StoreApp.Id, At(6));

        Assert.Equal([300], storeGame.ProcessesToClose([Steam, StoreApp]).Select(p => p.Id));
        Assert.Empty(storeGame.ProcessesToKill([Steam, StoreApp]));
    }

    [Fact]
    public void Launch_NeverTouchesTheConsoleItself()
    {
        var console = new ProcessInfo(ConsolePid, @"D:\Spiele\RatioConsole.exe", Launch.AddHours(-1));
        var session = new LaunchSession(Entry(@"D:\Spiele", LaunchTarget.ForExecutable(@"D:\Spiele\spiel.exe", [], @"D:\Spiele")), null, ConsolePid, Launch);

        Assert.Empty(session.ProcessesToClose([console]));
        Assert.Empty(session.ProcessesToKill([console]));
    }

    [Fact]
    public void Launch_RecordsStartAndPlayTime()
    {
        var session = new LaunchSession(SteamGame(), null, ConsolePid, Launch);
        session.Update([Steam, Hades], Hades.Id, At(10));
        session.Update([Steam, Hades], Hades.Id, At(1810));
        Assert.Equal(SessionState.Ended, session.Update([Steam], ConsolePid, At(1815)));
        var data = new GameUserData { PlaySeconds = 100 };

        session.RecordPlayTime(data);

        Assert.Equal(At(10), data.LastPlayed);
        Assert.Equal(1900, data.PlaySeconds);
    }

    [Fact]
    public void Launch_RecordWithoutGameProcessKeepsPlayTime()
    {
        var session = new LaunchSession(SteamGame(), null, ConsolePid, Launch);
        Assert.Equal(SessionState.Ended, session.Update([Steam], ConsolePid, At(60)));
        var data = new GameUserData { PlaySeconds = 100 };

        session.RecordPlayTime(data);

        Assert.Equal(Launch, data.LastPlayed);
        Assert.Equal(100, data.PlaySeconds);
    }

    [Fact]
    public void Launch_LauncherInFrontKeepsWaitingAndKeepsFocus()
    {
        var riotClient = new ProcessInfo(400, @"C:\Riot Games\Riot Client\RiotClientServices.exe", Launch);
        var patching = new LaunchSession(SteamGame(), null, ConsolePid, Launch);

        Assert.Equal(SessionState.Starting, patching.Update([riotClient], riotClient.Id, At(60)));
        Assert.Equal(SessionState.Running, patching.Update([riotClient, Hades], Hades.Id, At(300)));

        var stuck = new LaunchSession(SteamGame(), null, ConsolePid, Launch);
        Assert.Equal(SessionState.Ended, stuck.Update([riotClient], riotClient.Id, At(600)));
        Assert.False(stuck.ShouldReturnToConsole(riotClient.Id));
        Assert.True(stuck.ShouldReturnToConsole(null));
        Assert.True(stuck.ShouldReturnToConsole(ConsolePid));
        Assert.True(patching.ShouldReturnToConsole(riotClient.Id));
    }

    [Fact]
    public void Launch_ForegroundSkipsShellAndLaunchers()
    {
        var battleNet = new ProcessInfo(500, @"C:\Program Files (x86)\Battle.net\Battle.net.exe", Launch);
        var explorer = new ProcessInfo(501, @"C:\Windows\explorer.exe", Launch.AddHours(-1));
        var session = new LaunchSession(StoreGame(), null, ConsolePid, Launch);

        Assert.Equal(SessionState.Starting, session.Update([battleNet, explorer], battleNet.Id, At(5)));
        Assert.Equal(SessionState.Starting, session.Update([battleNet, explorer], explorer.Id, At(8)));
        Assert.Equal(SessionState.Running, session.Update([battleNet, explorer, StoreApp], StoreApp.Id, At(12)));
        Assert.Equal([StoreApp.Id], session.ProcessesToClose([battleNet, explorer, StoreApp]).Select(p => p.Id));
    }

    [Fact]
    public void Launch_ForegroundStarterHandsOverToGameWithinGrace()
    {
        var starter = new ProcessInfo(600, @"E:\Spiel\starter.exe", At(2));
        var game = new ProcessInfo(601, @"E:\Spiel\bin\spiel.exe", At(20));
        var session = new LaunchSession(StoreGame(), null, ConsolePid, Launch);

        Assert.Equal(SessionState.Running, session.Update([starter], starter.Id, At(5)));
        Assert.Equal(SessionState.Running, session.Update([], null, At(19)));
        Assert.Equal(SessionState.Running, session.Update([game], game.Id, At(20)));
        Assert.Equal(SessionState.Running, session.Update([game], ConsolePid, At(200)));
        Assert.Equal(At(5), session.StartedAt);

        var other = new ProcessInfo(602, @"E:\Anderes\anderes.exe", At(190));
        Assert.Equal(SessionState.Running, session.Update([other], other.Id, At(201)));
        Assert.Equal(SessionState.Ended, session.Update([other], other.Id, At(205)));
    }

    [Fact]
    public void Launch_TrackedDirectoriesCountAndAreStopped()
    {
        const string runtime = @"C:\Users\Konsole\AppData\Roaming\.minecraft\runtime";
        var launcher = new ProcessInfo(700, @"C:\Program Files (x86)\Minecraft Launcher\MinecraftLauncher.exe", Launch);
        var java = new ProcessInfo(701, $@"{runtime}\java-runtime-gamma\windows-x64\java-runtime-gamma\bin\javaw.exe", At(30));
        var game = Entry(@"C:\Program Files (x86)\Minecraft Launcher",
            LaunchTarget.ForExecutable(launcher.Path!, [], @"C:\Program Files (x86)\Minecraft Launcher")) with { TrackedDirectories = [runtime] };
        var session = new LaunchSession(game, launcher.Id, ConsolePid, Launch);

        Assert.Equal(SessionState.Running, session.Update([launcher], launcher.Id, At(5)));
        Assert.Equal(SessionState.Running, session.Update([java], java.Id, At(100)));
        Assert.Equal(SessionState.Running, session.Update([java], java.Id, At(1000)));
        Assert.Equal([700, 701], session.ProcessesToKill([launcher, java, Steam]).Select(p => p.Id));
    }

    private static GameEntry SteamGame() => Entry(HadesDir, LaunchTarget.ForUri("steam://rungameid/1145360"));

    private static GameEntry StoreGame() => Entry(null, LaunchTarget.ForPackagedApp("Studio.Spiel_abc!App"));

    private static GameEntry Entry(string? installDir, LaunchTarget launch) => new()
    {
        Id = "test:spiel",
        Title = "Spiel",
        Source = GameSource.Steam,
        Launch = launch,
        InstallDirectory = installDir,
    };

    private static DateTimeOffset At(int seconds) => Launch.AddSeconds(seconds);
}
