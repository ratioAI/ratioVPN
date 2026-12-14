using RatioConsole.Core.Watchdog;

namespace RatioConsole.Tests.Watchdog;

public class RestartPolicyTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 14, 20, 0, 0, TimeSpan.FromHours(1));

    [Fact]
    public void Restart_ImmediateFirstFiveTimes()
    {
        var policy = new RestartPolicy();
        Assert.Equal(RestartPolicy.NormalDelay, policy.NextDelay(Start));

        for (int i = 0; i < RestartPolicy.MaxQuickExits; i++)
        {
            var now = Start + TimeSpan.FromSeconds(10 * i);
            policy.RecordExit(now);
            Assert.Equal(RestartPolicy.NormalDelay, policy.NextDelay(now));
        }
        Assert.True(RestartPolicy.NormalDelay < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Restart_BacksOffAfterCrashLoop()
    {
        var policy = new RestartPolicy();
        for (int i = 0; i <= RestartPolicy.MaxQuickExits; i++) policy.RecordExit(Start + TimeSpan.FromSeconds(3 * i));

        Assert.Equal(RestartPolicy.BackoffDelay, policy.NextDelay(Start + TimeSpan.FromSeconds(20)));
        Assert.Equal(TimeSpan.FromSeconds(30), RestartPolicy.BackoffDelay);
    }

    [Fact]
    public void Restart_RecoversAfterQuietPeriod()
    {
        var policy = new RestartPolicy();
        for (int i = 0; i <= RestartPolicy.MaxQuickExits; i++) policy.RecordExit(Start + TimeSpan.FromSeconds(i));
        Assert.Equal(RestartPolicy.BackoffDelay, policy.NextDelay(Start + TimeSpan.FromSeconds(10)));

        // Zwei Minuten nach dem ersten Absturz zählt er nicht mehr mit, die Schleife gilt als vorbei.
        var later = Start + RestartPolicy.Window + TimeSpan.FromSeconds(1);
        Assert.Equal(RestartPolicy.NormalDelay, policy.NextDelay(later));
    }

    [Fact]
    public void Restart_SpreadOutExitsNeverBackOff()
    {
        var policy = new RestartPolicy();
        for (int i = 0; i < 20; i++)
        {
            var now = Start + TimeSpan.FromSeconds(30 * i);
            policy.RecordExit(now);
            Assert.Equal(RestartPolicy.NormalDelay, policy.NextDelay(now));
        }
    }
}
