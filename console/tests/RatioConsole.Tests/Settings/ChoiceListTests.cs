using RatioConsole.Core.Settings;

namespace RatioConsole.Tests.Settings;

public class ChoiceListTests
{
    [Fact]
    public void Choice_StopsAtEnds()
    {
        var choice = new ChoiceList<int>([0, 10, 20]);

        Assert.False(choice.CanMove(-1));
        Assert.False(choice.Move(-1));
        Assert.Equal(0, choice.Current);

        Assert.True(choice.Move(1));
        Assert.True(choice.Move(1));
        Assert.False(choice.Move(1));
        Assert.Equal(20, choice.Current);
        Assert.Equal(2, choice.Index);
        Assert.True(choice.CanMove(-1));
    }

    [Theory]
    [InlineData(120, 120)]
    [InlineData(37, 40)]
    [InlineData(35, 30)]
    [InlineData(-20, 0)]
    [InlineData(900, 500)]
    public void Choice_FindsNearestValue(int value, int expected)
    {
        var choice = ChoiceList.AtNearest(ChoiceList.Range(0, 500, 10), value);
        Assert.Equal(expected, choice.Current);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(20, 15)]
    [InlineData(1, 5)]
    [InlineData(240, 60)]
    public void Choice_NearestUsesPosition(int minutes, int expected)
    {
        // „Nie“ (0) steht rechts von 60 min; ein krummer Wert landet nie zufällig dort.
        int[] values = [5, 10, 15, 30, 60, 0];
        var choice = ChoiceList.AtNearest(values, minutes, m => m <= 0 ? double.MaxValue : m);
        Assert.Equal(expected, choice.Current);
    }

    [Fact]
    public void Choice_RangeIncludesBothEnds()
    {
        var values = ChoiceList.Range(0, 500, 10);
        Assert.Equal(51, values.Count);
        Assert.Equal(0, values[0]);
        Assert.Equal(500, values[^1]);
    }

    [Fact]
    public void Choice_NeedsValues() =>
        Assert.Throws<ArgumentException>(() => new ChoiceList<string>([]));
}
