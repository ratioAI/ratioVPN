using RatioConsole.Core.Browser;

namespace RatioConsole.Tests.Browser;

public class TabListTests
{
    [Fact]
    public void Tabs_StartWithOneBlankTab()
    {
        var tabs = new TabList();

        var tab = Assert.Single(tabs.Tabs);
        Assert.True(tab.IsBlank);
        Assert.Same(tab, tabs.Active);
    }

    [Fact]
    public void Tabs_MaxEight()
    {
        var tabs = new TabList();
        for (int i = 1; i < TabList.MaxTabs; i++) Assert.NotNull(tabs.Add($"https://example.com/{i}"));

        Assert.True(tabs.IsFull);
        Assert.Null(tabs.Add("https://example.com/neun"));
        Assert.Equal(TabList.MaxTabs, tabs.Tabs.Count);
        Assert.Equal("https://example.com/7", tabs.Active.Url);
    }

    [Fact]
    public void Tabs_ClosingLastLeavesBlank()
    {
        var tabs = new TabList();
        var only = tabs.Add("https://example.com")!;
        tabs.Close(tabs.Tabs[0].Id);

        tabs.Close(only.Id);

        var left = Assert.Single(tabs.Tabs);
        Assert.True(left.IsBlank);
        Assert.NotEqual(only.Id, left.Id);
        Assert.Same(left, tabs.Active);
    }

    [Fact]
    public void Tabs_ClosingActiveSelectsNeighbour()
    {
        var tabs = new TabList();
        var a = tabs.Add("https://a.example")!;
        var b = tabs.Add("https://b.example")!;
        var c = tabs.Add("https://c.example")!;

        tabs.Select(b.Id);
        tabs.Close(b.Id);
        Assert.Equal(c.Id, tabs.Active.Id);

        tabs.Close(c.Id);
        Assert.Equal(a.Id, tabs.Active.Id);
    }

    [Fact]
    public void Tabs_UpdateKeepsPositionAndMode()
    {
        var tabs = new TabList();
        var tv = tabs.Add("https://www.youtube.com/tv", isTv: true)!;

        tabs.Update(tv.Id, "https://www.youtube.com/tv#/watch", "YouTube");

        var updated = tabs.Tabs[1];
        Assert.Equal(("https://www.youtube.com/tv#/watch", "YouTube", true), (updated.Url, updated.Title, updated.IsTv));
        Assert.Same(updated, tabs.Active);
    }

    [Fact]
    public void Tabs_FindsTheTvTabOfTheSameHost()
    {
        var tabs = new TabList();
        tabs.Add("https://www.youtube.com/watch?v=1");
        var tv = tabs.Add("https://www.youtube.com/tv", isTv: true)!;
        tabs.Update(tv.Id, "https://WWW.youtube.com/tv#/watch?v=2", "YouTube");
        tabs.Add("https://de.wikipedia.org");

        Assert.Equal(tv.Id, tabs.FindTv("https://www.youtube.com/tv")?.Id);
        Assert.Null(tabs.FindTv("https://www.netflix.com"));
        Assert.Null(tabs.FindTv("keine Adresse"));
    }

    [Theory]
    [InlineData("https://de.wikipedia.org/wiki/Konsole", "de.wikipedia.org")]
    [InlineData("about:blank", "about:blank")]
    public void Tabs_TitleIsHostUntilThePageNamesItself(string url, string expected)
    {
        Assert.Equal(expected, TabList.TitleFor(url));
    }
}
