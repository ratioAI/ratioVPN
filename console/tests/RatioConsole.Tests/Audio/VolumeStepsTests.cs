using RatioConsole.Core.Audio;

namespace RatioConsole.Tests.Audio;

public class VolumeStepsTests
{
    [Theory]
    [InlineData(42, 1, 45)]
    [InlineData(42, -1, 40)]
    [InlineData(45, 1, 50)]
    [InlineData(45, -1, 40)]
    public void Volume_StepSnapsToFivePercent(int percent, int direction, int expected) =>
        Assert.Equal(expected, VolumeSteps.Next(percent, direction));

    [Theory]
    [InlineData(100, 1, 100)]
    [InlineData(98, 1, 100)]
    [InlineData(0, -1, 0)]
    [InlineData(3, -1, 0)]
    [InlineData(140, -1, 95)]
    public void Volume_StepClampsAtEnds(int percent, int direction, int expected) =>
        Assert.Equal(expected, VolumeSteps.Next(percent, direction));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(42, 8)]
    [InlineData(48, 10)]
    [InlineData(100, 20)]
    public void Volume_LitSegments(int percent, int expected) =>
        Assert.Equal(expected, VolumeSteps.LitSegments(percent));
}
