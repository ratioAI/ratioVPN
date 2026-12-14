using RatioConsole.Core.Display;

namespace RatioConsole.Tests.Display;

public class DisplayModeListTests
{
    private static readonly DisplayMode[] Modes =
    [
        new(1920, 1080, 60),
        new(3840, 2160, 30),
        new(1280, 720, 60),
        new(1920, 1080, 120),
        new(3840, 2160, 60),
        new(1920, 1080, 60),
        new(1920, 1200, 60),
        new(1920, 1080, 50),
    ];

    [Fact]
    public void Display_ResolutionsUniqueAndAscending()
    {
        Assert.Equal(
            [new DisplaySize(1280, 720), new DisplaySize(1920, 1080), new DisplaySize(1920, 1200), new DisplaySize(3840, 2160)],
            DisplayModeList.Resolutions(Modes));
    }

    [Fact]
    public void Display_RatesOfOneResolution()
    {
        Assert.Equal([50, 60, 120], DisplayModeList.RefreshRates(Modes, new DisplaySize(1920, 1080)));
        Assert.Empty(DisplayModeList.RefreshRates(Modes, new DisplaySize(800, 600)));
    }

    [Theory]
    [InlineData(120, 1920, 1080, 120)]
    [InlineData(120, 3840, 2160, 60)]
    [InlineData(30, 1280, 720, 60)]
    [InlineData(50, 1920, 1200, 60)]
    public void Display_NewResolutionKeepsRateOrFallsBack(int currentRate, int width, int height, int expectedRate)
    {
        var mode = DisplayModeList.WithResolution(Modes, new DisplaySize(width, height), currentRate);
        Assert.Equal(new DisplayMode(width, height, expectedRate), mode);
    }

    [Fact]
    public void Display_NewResolutionWithoutHighRatesTakesHighest()
    {
        DisplayMode[] modes = [new(1920, 1080, 60), new(2560, 1440, 30), new(2560, 1440, 24)];
        Assert.Equal(new DisplayMode(2560, 1440, 30), DisplayModeList.WithResolution(modes, new DisplaySize(2560, 1440), 60));
        Assert.Null(DisplayModeList.WithResolution(modes, new DisplaySize(800, 600), 60));
    }
}
