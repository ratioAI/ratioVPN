using RatioConsole.Core.Library;

namespace RatioConsole.Tests.Library;

public class RunningTimeTests
{
    [Theory]
    [InlineData(30, "gerade gestartet")]
    [InlineData(5 * 60, "seit 5 min")]
    [InlineData(59 * 60 + 59, "seit 59 min")]
    [InlineData(83 * 60, "seit 1:23 h")]
    [InlineData(10 * 3600 + 5 * 60, "seit 10:05 h")]
    public void RunningTime_MinutesAndHours(int seconds, string expected) =>
        Assert.Equal(expected, RunningTime.Describe(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void RunningTime_ClockSkewCountsAsJustStarted() =>
        Assert.Equal("gerade gestartet", RunningTime.Describe(TimeSpan.FromMinutes(-3)));
}
