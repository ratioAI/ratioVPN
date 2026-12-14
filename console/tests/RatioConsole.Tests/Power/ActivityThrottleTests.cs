using RatioConsole.Core.Power;

namespace RatioConsole.Tests.Power;

public class ActivityThrottleTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 14, 21, 0, 0, TimeSpan.FromHours(1));

    [Fact]
    public void Throttle_ReportsFirstInputAtOnce()
    {
        Assert.True(new ActivityThrottle().ShouldReport(Start));
    }

    [Fact]
    public void Throttle_SkipsInputsWithinInterval()
    {
        var throttle = new ActivityThrottle();
        throttle.ShouldReport(Start);

        Assert.False(throttle.ShouldReport(Start + TimeSpan.FromSeconds(1)));
        Assert.False(throttle.ShouldReport(Start + ActivityThrottle.Interval - TimeSpan.FromSeconds(1)));
        Assert.True(throttle.ShouldReport(Start + ActivityThrottle.Interval));
    }

    [Fact]
    public void Throttle_IntervalStaysBelowShortestWindowsTimeout()
    {
        // Die kürzeste Zeit bis Bildschirm aus oder Ruhezustand, die Windows anbietet, ist eine Minute.
        Assert.True(ActivityThrottle.Interval < TimeSpan.FromMinutes(1));
    }

    [Fact]
    public void Throttle_ReportsAfterClockWentBack()
    {
        var throttle = new ActivityThrottle();
        throttle.ShouldReport(Start);

        Assert.True(throttle.ShouldReport(Start - TimeSpan.FromHours(1)));
        Assert.False(throttle.ShouldReport(Start - TimeSpan.FromHours(1) + TimeSpan.FromSeconds(5)));
    }
}
