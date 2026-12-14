using RatioConsole.Core.Library;

namespace RatioConsole.Tests.Library;

public class GameMetaTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 21, 47, 0, TimeSpan.FromHours(1));

    [Fact]
    public void Meta_SourceHoursAndYesterday()
    {
        var data = new GameUserData { PlaySeconds = 42 * 3600 + 1200, LastPlayed = Now.AddDays(-1) };
        Assert.Equal("Steam · 42 h · gestern", GameMeta.Describe(GameSource.Steam, data, Now));
    }

    [Fact]
    public void Meta_NewGameShowsOnlySource()
    {
        Assert.Equal("Epic", GameMeta.Describe(GameSource.Epic, new GameUserData(), Now));
    }

    [Theory]
    [InlineData(59, null)]
    [InlineData(60, "1 min")]
    [InlineData(3599, "59 min")]
    [InlineData(7200, "2 h")]
    public void Meta_PlayTime(long seconds, string? expected) => Assert.Equal(expected, GameMeta.FormatPlayTime(seconds));

    [Fact]
    public void Meta_LastPlayedRanges()
    {
        Assert.Equal("heute", GameMeta.FormatLastPlayed(Now.AddHours(-3), Now));
        Assert.Equal("vor 3 Tagen", GameMeta.FormatLastPlayed(Now.AddDays(-3), Now));
        Assert.Equal("01.11.", GameMeta.FormatLastPlayed(new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.FromHours(1)), Now));
        Assert.Equal("01.11.2025", GameMeta.FormatLastPlayed(new DateTimeOffset(2025, 11, 1, 12, 0, 0, TimeSpan.FromHours(1)), Now));
    }

    [Fact]
    public void Meta_LateEveningIsStillToday()
    {
        var lastNight = new DateTimeOffset(2026, 12, 14, 0, 30, 0, TimeSpan.FromHours(1));
        Assert.Equal("heute", GameMeta.FormatLastPlayed(lastNight, Now));
    }
}
