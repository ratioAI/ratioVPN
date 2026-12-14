using RatioConsole.Core.Library;

namespace RatioConsole.Tests.Library;

public class ManualGameTitleTests
{
    [Theory]
    [InlineData(@"D:\Spiele\Hollow Knight\hollow_knight.exe", "Hollow Knight", "Hollow Knight")]
    [InlineData(@"C:\Spiele\mc\MinecraftLauncher.exe", "Minecraft® Launcher", "Minecraft Launcher")]
    [InlineData(@"C:\Spiele\foo\Foo.exe", "Foo ™ Deluxe ©", "Foo Deluxe")]
    [InlineData(@"C:\Spiele\x\Spiel.exe", "   ", "Spiel")]
    [InlineData(@"C:\Users\Public\Desktop\Celeste.lnk", null, "Celeste")]
    public void ManualTitle_FromProductNameOrFileName(string path, string? productName, string expected) =>
        Assert.Equal(expected, ManualGameTitle.From(path, productName));
}
