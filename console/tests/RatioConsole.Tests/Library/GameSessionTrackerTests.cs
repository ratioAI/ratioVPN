using RatioConsole.Core.Library;

namespace RatioConsole.Tests.Library;

public class GameSessionTrackerTests
{
    private const string InstallDir = @"C:\Games\Foo";
    private static readonly DateTimeOffset Launch = new(2026, 12, 14, 20, 0, 0, TimeSpan.FromHours(1));

    private static readonly ProcessInfo Steam = new(100, @"C:\Program Files (x86)\Steam\steam.exe", Launch.AddHours(-2));
    private static readonly ProcessInfo Game = new(200, @"c:/games/foo/bin/x64/Foo.exe", Launch.AddSeconds(2));
    private static readonly ProcessInfo Bootstrapper = new(150, @"C:\Games\Foo\start_protected_game.exe", Launch.AddSeconds(1));

    [Fact]
    public void Session_EndsAfterFiveSecondsWithoutProcess()
    {
        var tracker = new GameSessionTracker(InstallDir, null, Launch);

        Assert.Equal(SessionState.Starting, tracker.Update([Steam], At(1)));
        Assert.Equal(SessionState.Running, tracker.Update([Steam, Game], At(2)));
        Assert.Equal(SessionState.Running, tracker.Update([Steam, Game], At(70)));
        Assert.Equal(SessionState.Running, tracker.Update([Steam], At(71)));
        Assert.Equal(SessionState.Running, tracker.Update([Steam], At(74)));
        Assert.Equal(SessionState.Ended, tracker.Update([Steam], At(75)));

        Assert.Equal(At(2), tracker.StartedAt);
        Assert.Equal(At(70), tracker.EndedAt);
        Assert.Equal(TimeSpan.FromSeconds(68), tracker.PlayedDuration);
        Assert.Equal(SessionState.Ended, tracker.Update([Steam, Game], At(76)));
    }

    [Fact]
    public void Session_GivesUpAfterGraceWhenNothingEverRan()
    {
        var tracker = new GameSessionTracker(InstallDir, null, Launch);

        Assert.Equal(SessionState.Starting, tracker.Update([Steam], At(59)));
        Assert.Equal(SessionState.Ended, tracker.Update([Steam], At(60)));

        Assert.Null(tracker.StartedAt);
        Assert.Equal(TimeSpan.Zero, tracker.PlayedDuration);
    }

    [Fact]
    public void Session_SurvivesLauncherHandoffWithinGrace()
    {
        var tracker = new GameSessionTracker(InstallDir, null, Launch);

        Assert.Equal(SessionState.Running, tracker.Update([Steam, Bootstrapper], At(1)));
        Assert.Equal(SessionState.Running, tracker.Update([Steam, Bootstrapper], At(3)));
        for (int second = 4; second < 40; second++)
            Assert.Equal(SessionState.Running, tracker.Update([Steam], At(second)));
        Assert.Equal(SessionState.Running, tracker.Update([Steam, Game], At(40)));
        Assert.Equal(SessionState.Running, tracker.Update([Steam, Game], At(100)));

        Assert.Equal(SessionState.Ended, tracker.Update([Steam], At(105)));
        Assert.Equal(At(1), tracker.StartedAt);
        Assert.Equal(TimeSpan.FromSeconds(99), tracker.PlayedDuration);
    }

    [Fact]
    public void Session_EndsAtGraceWhenHandoffNeverHappens()
    {
        var tracker = new GameSessionTracker(InstallDir, null, Launch);

        tracker.Update([Bootstrapper], At(1));
        Assert.Equal(SessionState.Running, tracker.Update([], At(59)));
        Assert.Equal(SessionState.Ended, tracker.Update([], At(60)));
        Assert.Equal(At(1), tracker.EndedAt);
    }

    [Fact]
    public void Session_SurvivesGameRestartGap()
    {
        var tracker = new GameSessionTracker(InstallDir, null, Launch);
        var restarted = Game with { Id = 321, StartTime = At(104) };

        tracker.Update([Game], At(2));
        tracker.Update([Game], At(100));
        for (int second = 101; second < 104; second++)
            Assert.Equal(SessionState.Running, tracker.Update([], At(second)));
        Assert.Equal(SessionState.Running, tracker.Update([restarted], At(104)));
        Assert.Equal(SessionState.Running, tracker.Update([], At(108)));
        Assert.Equal(SessionState.Ended, tracker.Update([], At(109)));
    }

    [Fact]
    public void Session_DirectoryBoundary()
    {
        var tracker = new GameSessionTracker(InstallDir, null, Launch);
        var neighbour = new ProcessInfo(300, @"C:\Games\FooBar\x.exe", Launch);

        Assert.False(tracker.Matches(neighbour));
        Assert.True(tracker.Matches(Game));
        Assert.Equal(SessionState.Starting, tracker.Update([neighbour], At(30)));
        Assert.Equal(SessionState.Ended, tracker.Update([neighbour], At(60)));
    }

    [Fact]
    public void Session_FallbackProcessWithoutInstallDirectory()
    {
        var store = new ProcessInfo(4242, null, At(3));
        var reusedId = store with { StartTime = At(50) };
        var tracker = new GameSessionTracker(null, 4242, Launch);

        Assert.Equal(SessionState.Running, tracker.Update([Steam, store], At(5)));
        Assert.Equal(SessionState.Running, tracker.Update([store], At(80)));
        Assert.False(tracker.Matches(reusedId));
        Assert.Equal(SessionState.Running, tracker.Update([reusedId], At(84)));
        Assert.Equal(SessionState.Ended, tracker.Update([reusedId], At(85)));
    }

    private static DateTimeOffset At(int seconds) => Launch.AddSeconds(seconds);
}
