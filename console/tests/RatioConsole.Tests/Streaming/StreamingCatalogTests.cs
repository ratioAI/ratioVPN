using RatioConsole.Core.Settings;
using RatioConsole.Core.Streaming;

namespace RatioConsole.Tests.Streaming;

public class StreamingCatalogTests
{
    [Fact]
    public void Catalog_DefaultsVpnOffExceptYouTube()
    {
        var tiles = StreamingCatalog.Tiles(new StreamingSettings());

        Assert.Equal(
            ["netflix", "disneyplus", "primevideo", "joyn", "ard", "zdf", "youtube", "spotify"],
            tiles.Select(t => t.Id));
        Assert.Equal(["youtube"], tiles.Where(t => t.UseVpn).Select(t => t.Id));
        var youTube = tiles.Single(t => t.Id == "youtube");
        Assert.Equal(StreamingLaunch.BrowserTv, youTube.Launch);
        Assert.Equal("https://www.youtube.com/tv", youTube.Url);
        Assert.All(tiles.Where(t => t.Id != "youtube"), t => Assert.Equal(StreamingLaunch.EdgeApp, t.Launch));
    }

    [Fact]
    public void Catalog_EntriesMatchTheSpec()
    {
        var netflix = Assert.Single(StreamingCatalog.Defaults, t => t.Id == "netflix");

        Assert.Equal(new StreamingTile("netflix", "Netflix", "https://www.netflix.com", "#E50914", StreamingLaunch.EdgeApp, DefaultVpn: false), netflix);
        Assert.All(StreamingCatalog.Defaults, t =>
        {
            Assert.Matches("^#[0-9A-F]{6}$", t.BrandColor);
            Assert.StartsWith("https://", t.Url);
        });
        Assert.Equal(StreamingCatalog.Defaults.Count, StreamingCatalog.Defaults.Select(t => t.Id).Distinct().Count());
    }

    [Fact]
    public void Catalog_AppliesOverridesAndHidden()
    {
        string image = Path.Combine(Path.GetTempPath(), "netflix.png");
        var settings = new StreamingSettings
        {
            VpnByTile = new() { ["netflix"] = true, ["zdf"] = false, ["unbekannt"] = true },
            HiddenTiles = ["joyn", "spotify", "unbekannt"],
            ImageByTile = new() { ["netflix"] = image },
        };

        var tiles = StreamingCatalog.Tiles(settings);

        Assert.Equal(["netflix", "disneyplus", "primevideo", "ard", "zdf", "youtube"], tiles.Select(t => t.Id));
        var netflix = tiles[0];
        Assert.True(netflix.UseVpn);
        Assert.False(netflix.DefaultVpn);
        Assert.Equal(image, netflix.ImagePath);
        Assert.False(tiles.Single(t => t.Id == "zdf").UseVpn);
        Assert.Null(tiles.Single(t => t.Id == "ard").ImagePath);
    }

    [Fact]
    public void Catalog_BrowserTilesAlwaysUseVpn()
    {
        var settings = new StreamingSettings { VpnByTile = new() { ["youtube"] = false } };

        var youTube = StreamingCatalog.Tiles(settings).Single(t => t.Id == "youtube");

        Assert.True(youTube.UseVpn);
        Assert.False(youTube.CanChooseVpn);
        Assert.True(StreamingCatalog.Tiles(settings).Single(t => t.Id == "netflix").CanChooseVpn);
    }

    [Theory]
    [InlineData("bilder/netflix.png")]
    [InlineData("https://example.com/netflix.png")]
    [InlineData("")]
    public void Catalog_IgnoresImagesWithoutFullPath(string image)
    {
        var settings = new StreamingSettings { ImageByTile = new() { ["netflix"] = image } };

        Assert.Null(StreamingCatalog.Tiles(settings).Single(t => t.Id == "netflix").ImagePath);
    }

    [Fact]
    public void Catalog_StoresOnlyDifferencesFromTheDefault()
    {
        var settings = new StreamingSettings();

        StreamingCatalog.SetVpn(settings, "netflix", true);
        Assert.Equal(new Dictionary<string, bool> { ["netflix"] = true }, settings.VpnByTile);

        StreamingCatalog.SetVpn(settings, "netflix", false);
        Assert.Empty(settings.VpnByTile);

        StreamingCatalog.SetVpn(settings, "youtube", false);
        StreamingCatalog.SetVpn(settings, "unbekannt", true);
        Assert.Empty(settings.VpnByTile);
    }

    [Fact]
    public void Catalog_HideAddsEachTileOnce()
    {
        var settings = new StreamingSettings();

        StreamingCatalog.Hide(settings, "joyn");
        StreamingCatalog.Hide(settings, "joyn");
        StreamingCatalog.Hide(settings, "unbekannt");

        Assert.Equal(["joyn"], settings.HiddenTiles);
    }

    [Fact]
    public void Catalog_ToleratesMissingListsInSettings()
    {
        var settings = new StreamingSettings { VpnByTile = null!, HiddenTiles = null!, ImageByTile = null! };

        Assert.Equal(StreamingCatalog.Defaults.Count, StreamingCatalog.Tiles(settings).Count);

        StreamingCatalog.SetVpn(settings, "netflix", true);
        StreamingCatalog.Hide(settings, "joyn");
        Assert.True(settings.VpnByTile["netflix"]);
        Assert.Equal(["joyn"], settings.HiddenTiles);
    }
}
