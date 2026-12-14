using RatioConsole.Core.Navigation;

namespace RatioConsole.Tests.Navigation;

public class SpatialNavigatorTests
{
    private static readonly RectD Origin = new(100, 100, 200, 300);

    [Fact]
    public void Spatial_PrefersAlignedNeighbour()
    {
        var candidates = new List<RectD>
        {
            new(320, 450, 200, 300),  // schräg darunter, näher
            new(330, 100, 200, 300),  // gleiche Zeile
        };
        Assert.Equal(1, SpatialNavigator.FindNext(Origin, candidates, NavDirection.Right));
    }

    [Fact]
    public void Spatial_ReturnsNullAtEdge()
    {
        var candidates = new List<RectD> { new(330, 100, 200, 300), new(560, 100, 200, 300) };
        Assert.Null(SpatialNavigator.FindNext(Origin, candidates, NavDirection.Left));
    }

    [Fact]
    public void Spatial_DownPicksTileUnderneathNotFarLeft()
    {
        var candidates = new List<RectD>
        {
            new(0, 500, 90, 140),
            new(120, 520, 320, 180),
            new(460, 520, 320, 180),
        };
        Assert.Equal(1, SpatialNavigator.FindNext(Origin, candidates, NavDirection.Down));
    }

    [Fact]
    public void Spatial_IgnoresItself()
    {
        Assert.Null(SpatialNavigator.FindNext(Origin, new List<RectD> { Origin }, NavDirection.Right));
    }

    [Fact]
    public void Spatial_NearestInSameRowWins()
    {
        var candidates = new List<RectD> { new(560, 100, 200, 300), new(330, 100, 200, 300) };
        Assert.Equal(1, SpatialNavigator.FindNext(Origin, candidates, NavDirection.Right));
    }
}
