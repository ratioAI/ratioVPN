using RatioConsole.Core.Browser;

namespace RatioConsole.Tests.Browser;

public class AddressParserTests
{
    private const string Duck = "https://duckduckgo.com/?q=";

    [Theory]
    [InlineData("https://example.com", "https://example.com/")]
    [InlineData("http://Example.COM/Pfad?x=1", "http://example.com/Pfad?x=1")]
    [InlineData("  https://de.wikipedia.org/wiki/Bär  ", "https://de.wikipedia.org/wiki/B%C3%A4r")]
    public void Address_SchemeIsUrl(string input, string expected)
    {
        Assert.Equal(expected, AddressParser.ToUrl(input, "duckduckgo"));
    }

    [Theory]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("steam://rungameid/10")]
    [InlineData("javascript:alert(1)")]
    public void Address_OtherSchemesAreSearched(string input)
    {
        Assert.StartsWith(Duck, AddressParser.ToUrl(input, "duckduckgo"));
    }

    [Theory]
    [InlineData("https://accounts.example.com/login?x=1")]
    [InlineData("HTTP://example.com")]
    public void Address_WebAddressIsHttpOrHttps(string url)
    {
        Assert.True(AddressParser.IsWebAddress(url));
    }

    [Theory]
    [InlineData("about:blank")]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("mailto:a@example.com")]
    [InlineData("example.com")]
    [InlineData("")]
    [InlineData(null)]
    public void Address_EverythingElseIsNoWebAddress(string? url)
    {
        Assert.False(AddressParser.IsWebAddress(url));
    }

    [Theory]
    [InlineData("example.com wetter")]
    [InlineData("wie spät ist es")]
    [InlineData("https://example.com und mehr")]
    public void Address_SpaceIsSearch(string input)
    {
        Assert.Equal(Duck + Uri.EscapeDataString(input), AddressParser.ToUrl(input, "duckduckgo"));
    }

    [Theory]
    [InlineData("example.com", "https://example.com/")]
    [InlineData("de.wikipedia.org/wiki/Konsole", "https://de.wikipedia.org/wiki/Konsole")]
    [InlineData("bücher.de", "https://bücher.de/")]
    [InlineData("my-site.co.uk:8443/a?b=c#d", "https://my-site.co.uk:8443/a?b=c#d")]
    public void Address_HostLikeGetsHttps(string input, string expected)
    {
        Assert.Equal(expected, AddressParser.ToUrl(input, "duckduckgo"));
    }

    [Theory]
    [InlineData("192.168.178.1", "https://192.168.178.1/")]
    [InlineData("192.168.178.1:8080", "https://192.168.178.1:8080/")]
    [InlineData("10.0.0.2:3000/status", "https://10.0.0.2:3000/status")]
    public void Address_IpWithPort(string input, string expected)
    {
        Assert.Equal(expected, AddressParser.ToUrl(input, "duckduckgo"));
    }

    [Theory]
    [InlineData("localhost", "https://localhost/")]
    [InlineData("localhost:5173/app", "https://localhost:5173/app")]
    [InlineData("[::1]", "https://[::1]/")]
    [InlineData("[::1]:8080", "https://[::1]:8080/")]
    public void Address_LocalhostAndIpv6(string input, string expected)
    {
        Assert.Equal(expected, AddressParser.ToUrl(input, "duckduckgo"));
    }

    [Fact]
    public void Address_UmlautSearchEncoded()
    {
        Assert.Equal("https://duckduckgo.com/?q=Wetter%20M%C3%BCnchen", AddressParser.ToUrl("Wetter München", "duckduckgo"));
        Assert.Equal("https://www.google.com/search?q=Gr%C3%BC%C3%9Fe%20%26%20K%C3%A4se", AddressParser.ToUrl("Grüße & Käse", "google"));
    }

    [Theory]
    [InlineData("wetter")]
    [InlineData("3.14")]
    [InlineData("1.2.3")]
    [InlineData("example.com:99999")]
    [InlineData("-bad-.com")]
    [InlineData("name@example.com")]
    [InlineData("localhost:abc")]
    public void Address_SingleWordIsSearch(string input)
    {
        Assert.Equal(Duck + Uri.EscapeDataString(input), AddressParser.ToUrl(input, "duckduckgo"));
    }

    [Fact]
    public void Address_EmptyIsNothing()
    {
        Assert.Null(AddressParser.ToUrl("   ", "duckduckgo"));
    }

    [Theory]
    [InlineData("duckduckgo", "https://duckduckgo.com/?q=a")]
    [InlineData("google", "https://www.google.com/search?q=a")]
    [InlineData("startpage", "https://www.startpage.com/do/search?q=a")]
    [InlineData("ecosia", "https://www.ecosia.org/search?q=a")]
    [InlineData("bing", "https://www.bing.com/search?q=a")]
    [InlineData("unbekannt", "https://duckduckgo.com/?q=a")]
    public void Search_EnginesAndFallback(string engine, string expected)
    {
        Assert.Equal(expected, SearchEngines.SearchUrl(engine, "a"));
    }
}
