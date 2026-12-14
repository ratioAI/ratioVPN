using RatioConsole.Core.Power;
using RatioConsole.Core.Settings;

namespace RatioConsole.Tests.Power;

public class IdleWatchTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 14, 21, 0, 0, TimeSpan.FromHours(1));

    private static IdleWatch Watch(int minutes) => new(new PowerSettings { IdleMinutes = minutes }, Start);

    private static bool InMenu(IdleWatch watch, TimeSpan after) =>
        watch.ShouldBlank(Start + after, isGameRunning: false, isStreaming: false, isConsoleInFront: true);

    [Fact]
    public void Idle_FiresAfterThreshold()
    {
        var watch = Watch(15);
        Assert.False(InMenu(watch, TimeSpan.FromMinutes(15) - TimeSpan.FromSeconds(1)));
        Assert.True(InMenu(watch, TimeSpan.FromMinutes(15)));
    }

    [Fact]
    public void Idle_NotDuringGameOrStreaming()
    {
        var watch = Watch(15);
        var late = Start + TimeSpan.FromMinutes(40);
        Assert.False(watch.ShouldBlank(late, isGameRunning: true, isStreaming: false, isConsoleInFront: true));
        Assert.False(watch.ShouldBlank(late, isGameRunning: false, isStreaming: true, isConsoleInFront: true));
        Assert.False(watch.ShouldBlank(late, isGameRunning: false, isStreaming: false, isConsoleInFront: false));

        // Nach dem Spiel beginnt die Wartezeit neu, statt sofort schwarz zu werden.
        Assert.False(InMenu(watch, TimeSpan.FromMinutes(41)));
        Assert.True(InMenu(watch, TimeSpan.FromMinutes(55)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Idle_NeverWhenZero(int minutes)
    {
        var watch = Watch(minutes);
        Assert.False(InMenu(watch, TimeSpan.FromHours(10)));
    }

    [Fact]
    public void Idle_TouchResets()
    {
        var watch = Watch(15);
        watch.Touch(Start + TimeSpan.FromMinutes(10));
        Assert.False(InMenu(watch, TimeSpan.FromMinutes(20)));
        Assert.True(InMenu(watch, TimeSpan.FromMinutes(25)));
    }

    [Fact]
    public void Idle_OlderTouchDoesNotRewind()
    {
        var watch = Watch(15);
        watch.Touch(Start + TimeSpan.FromMinutes(10));
        watch.Touch(Start + TimeSpan.FromMinutes(2));
        Assert.False(InMenu(watch, TimeSpan.FromMinutes(20)));
    }

    [Fact]
    public void Idle_FollowsChangedSetting()
    {
        var settings = new PowerSettings { IdleMinutes = 15 };
        var watch = new IdleWatch(settings, Start);
        settings.IdleMinutes = 5;
        Assert.True(watch.ShouldBlank(Start + TimeSpan.FromMinutes(5), false, false, true));
    }
}
