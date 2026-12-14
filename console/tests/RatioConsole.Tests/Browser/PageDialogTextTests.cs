using RatioConsole.Core.Browser;

namespace RatioConsole.Tests.Browser;

public class PageDialogTextTests
{
    [Fact]
    public void DialogTitle_TakesTheFirstLine()
    {
        Assert.Equal("Eintrag löschen?", PageDialogText.TitleFor("\n  Eintrag löschen?  \r\nDas lässt sich nicht rückgängig machen."));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \n ")]
    [InlineData(null)]
    public void DialogTitle_EmptyMessageGetsAFixedTitle(string? message)
    {
        Assert.Equal(PageDialogText.EmptyTitle, PageDialogText.TitleFor(message));
    }

    [Fact]
    public void DialogTitle_LongLinesAreShortened()
    {
        string title = PageDialogText.TitleFor(new string('a', 200));

        Assert.Equal(PageDialogText.MaxTitleLength, title.Length);
        Assert.EndsWith("…", title, StringComparison.Ordinal);
    }

    [Fact]
    public void DialogTitle_DoesNotSplitAnEmoji()
    {
        // Das Emoji beginnt genau dort, wo gekürzt wird.
        string prefix = new('a', PageDialogText.MaxTitleLength - 2);

        string title = PageDialogText.TitleFor(prefix + "\U0001F600 und mehr");

        Assert.Equal(prefix + "…", title);
    }
}
