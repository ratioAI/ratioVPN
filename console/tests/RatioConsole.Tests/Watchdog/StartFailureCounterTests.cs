using RatioConsole.Core.Watchdog;

namespace RatioConsole.Tests.Watchdog;

public class StartFailureCounterTests
{
    private static readonly TimeSpan Quick = StartFailureCounter.QuickExitLimit - TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Long = TimeSpan.FromMinutes(5);

    [Fact]
    public void Counter_QuickExitsCountLikeFailedStarts()
    {
        var counter = new StartFailureCounter();

        Assert.False(counter.RecordExit(Quick));
        Assert.False(counter.RecordFailedStart());
        Assert.True(counter.RecordExit(Quick));
    }

    [Fact]
    public void Counter_FiresOnlyOncePerStreak()
    {
        var counter = new StartFailureCounter();
        for (int i = 1; i < StartFailureCounter.MaxFailures; i++) Assert.False(counter.RecordFailedStart());

        Assert.True(counter.RecordFailedStart());
        Assert.False(counter.RecordFailedStart());
        Assert.False(counter.RecordExit(Quick));
    }

    [Fact]
    public void Counter_LongRunStartsOver()
    {
        var counter = new StartFailureCounter();
        counter.RecordExit(Quick);
        counter.RecordExit(Quick);

        Assert.False(counter.RecordExit(Long));
        Assert.False(counter.RecordExit(Quick));
        Assert.False(counter.RecordExit(Quick));
        Assert.True(counter.RecordExit(Quick));
    }

    [Fact]
    public void Counter_ResetAllowsAnotherFallback()
    {
        var counter = new StartFailureCounter();
        for (int i = 0; i < StartFailureCounter.MaxFailures; i++) counter.RecordFailedStart();

        counter.Reset();

        Assert.False(counter.RecordExit(Quick));
        Assert.False(counter.RecordExit(Quick));
        Assert.True(counter.RecordExit(Quick));
    }
}
