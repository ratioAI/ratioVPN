using RatioConsole.Core.Updates;

namespace RatioConsole.Tests.Updates;

public class ConsoleVersionTests
{
    [Theory]
    [InlineData("0.1.0", "0.2.0")]
    [InlineData("0.9.0", "0.10.0")]
    [InlineData("1.0.0-beta.2", "1.0.0-beta.10")]
    [InlineData("1.0.0-alpha", "1.0.0-beta")]
    [InlineData("1.0.0-beta", "1.0.0")]
    public void Version_OrdersLikeSemVer(string lower, string higher)
    {
        Assert.True(ConsoleVersion.Parse(lower) < ConsoleVersion.Parse(higher));
        Assert.True(ConsoleVersion.Parse(higher) > ConsoleVersion.Parse(lower));
    }

    [Fact]
    public void Version_IgnoresBuildMetadata()
    {
        Assert.Equal(ConsoleVersion.Parse("0.1.0"), ConsoleVersion.Parse("0.1.0+4f2a9c1"));
        Assert.Equal("0.1.0", ConsoleVersion.Parse("0.1.0+4f2a9c1").ToString());
        Assert.Equal("1.2.3-rc.1", ConsoleVersion.Parse("1.2.3-rc.1").ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("1.2")]
    [InlineData("v1.2.3")]
    [InlineData("1.2.3.4")]
    [InlineData("1.2.x")]
    [InlineData("1.2.3-")]
    [InlineData("1.2.3-beta..1")]
    [InlineData("1.2.3-bet@")]
    [InlineData("1234567890.0.0")]
    public void Version_RejectsMalformed(string text)
    {
        Assert.False(ConsoleVersion.TryParse(text, out _));
    }
}
