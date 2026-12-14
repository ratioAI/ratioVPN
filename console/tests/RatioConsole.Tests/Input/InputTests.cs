using RatioConsole.Core.Input;

namespace RatioConsole.Tests.Input;

public class ButtonMapTests
{
    [Fact]
    public void ButtonMap_NintendoEastIsConfirm()
    {
        Assert.Equal(UiAction.Confirm, ButtonMap.ToAction(PadButton.East, ButtonLayout.Nintendo));
        Assert.Equal(UiAction.Back, ButtonMap.ToAction(PadButton.South, ButtonLayout.Nintendo));
    }

    [Fact]
    public void ButtonMap_XboxSouthIsConfirm()
    {
        Assert.Equal(UiAction.Confirm, ButtonMap.ToAction(PadButton.South, ButtonLayout.Xbox));
        Assert.Equal(UiAction.Back, ButtonMap.ToAction(PadButton.East, ButtonLayout.Xbox));
    }

    [Fact]
    public void ButtonMap_HintShowsPrintedLabelOfConfirmButton()
    {
        var confirm = ButtonMap.ToButton(UiAction.Confirm, ButtonLayout.Nintendo);
        Assert.Equal("A", ButtonMap.LabelFor(confirm!.Value, PadFamily.Nintendo));
        var swapped = ButtonMap.ToButton(UiAction.Confirm, ButtonLayout.Xbox);
        Assert.Equal("B", ButtonMap.LabelFor(swapped!.Value, PadFamily.Nintendo));
        Assert.Equal("A", ButtonMap.LabelFor(swapped.Value, PadFamily.Xbox));
    }

    [Fact]
    public void ButtonMap_EveryActionHasAButton()
    {
        foreach (var action in Enum.GetValues<UiAction>())
            Assert.NotNull(ButtonMap.ToButton(action, ButtonLayout.Nintendo));
    }
}

public class DirectionRepeaterTests
{
    [Fact]
    public void Repeater_FirstRepeatAfter380ms()
    {
        var repeater = new DirectionRepeater();
        Assert.Equal(UiAction.Right, repeater.Press(UiAction.Right, 0));
        Assert.Null(repeater.Tick(379));
        Assert.Equal(UiAction.Right, repeater.Tick(380));
        Assert.Null(repeater.Tick(380 + 89));
        Assert.Equal(UiAction.Right, repeater.Tick(380 + 90));
    }

    [Fact]
    public void Repeater_GetsFasterAfterEightRepeats()
    {
        var repeater = new DirectionRepeater();
        repeater.Press(UiAction.Down, 0);
        long now = DirectionRepeater.InitialDelayMs;
        for (int i = 0; i < DirectionRepeater.RepeatsBeforeFast; i++)
        {
            Assert.NotNull(repeater.Tick(now));
            now += i + 1 < DirectionRepeater.RepeatsBeforeFast ? DirectionRepeater.RepeatIntervalMs : DirectionRepeater.FastIntervalMs;
        }
        Assert.Equal(UiAction.Down, repeater.Tick(now));
    }

    [Fact]
    public void Repeater_StopsWhenHeldDirectionReleased()
    {
        var repeater = new DirectionRepeater();
        repeater.Press(UiAction.Left, 0);
        repeater.Release(UiAction.Up);
        Assert.Equal(UiAction.Left, repeater.Tick(500));
        repeater.Release(UiAction.Left);
        Assert.Null(repeater.Tick(10_000));
    }

    [Fact]
    public void Repeater_IndependentPerController()
    {
        var first = new DirectionRepeater();
        var second = new DirectionRepeater();
        first.Press(UiAction.Right, 0);
        second.Press(UiAction.Up, 100);
        first.ReleaseAll();
        Assert.Null(first.Tick(1_000));
        Assert.Equal(UiAction.Up, second.Tick(1_000));
    }

    [Fact]
    public void Repeater_LateTickEmitsOnlyOnce()
    {
        var repeater = new DirectionRepeater();
        repeater.Press(UiAction.Right, 0);
        Assert.Equal(UiAction.Right, repeater.Tick(5_000));
        Assert.Null(repeater.Tick(5_001));
    }
}

public class StickTests
{
    [Fact]
    public void Stick_DeadzoneAndHysteresis()
    {
        Assert.Null(StickDirection.From(0.49, 0, null));
        Assert.Equal(UiAction.Right, StickDirection.From(0.5, 0, null));
        Assert.Equal(UiAction.Right, StickDirection.From(0.36, 0.1, UiAction.Right));
        Assert.Null(StickDirection.From(0.34, 0, UiAction.Right));
    }

    [Fact]
    public void Stick_DominantAxisWins()
    {
        Assert.Equal(UiAction.Up, StickDirection.From(0.5, -0.8, null));
        Assert.Equal(UiAction.Left, StickDirection.From(-0.9, 0.6, null));
    }

    [Fact]
    public void Cursor_DeadzoneAndFullSpeed()
    {
        Assert.Equal((0d, 0d), CursorMotion.Step(0.1, 0.05, 0.016));
        var (dx, dy) = CursorMotion.Step(1, 0, 1);
        Assert.Equal(CursorMotion.MaxPixelsPerSecond, dx, 3);
        Assert.Equal(0, dy, 3);
    }

    [Fact]
    public void Cursor_HalfDeflectionIsMuchSlowerThanHalfSpeed()
    {
        var (dx, _) = CursorMotion.Step(0.5, 0, 1);
        Assert.InRange(dx, 1, CursorMotion.MaxPixelsPerSecond / 4);
    }
}
