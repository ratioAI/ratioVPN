using RatioConsole.Core.Library;
using RatioConsole.Core.Library.Formats;

namespace RatioConsole.Tests.Library;

public class FormatTests
{
    [Fact]
    public void Vdf_ParsesEscapesAndComments()
    {
        const string text = """
            // Kommentar vor dem ersten Schlüssel
            "LibraryFolders"
            {
                "0"
                {
                    "path"      "D:\\Zusätzliche Spiele\\SteamLibrary"   // Pfad mit doppelten Backslashes
                    "label"     "Sag \"Hallo\"\tbitte"
                    "notes"     "Zeile 1\nZeile 2"
                    "unknown"   "C:\Games"
                    contentid   -4711
                }
            }
            """;

        var root = VdfReader.Parse(text);
        var library = root.Child("libraryfolders")?.Child("0");

        Assert.NotNull(library);
        Assert.Equal(@"D:\Zusätzliche Spiele\SteamLibrary", library.Value("PATH"));
        Assert.Equal("Sag \"Hallo\"\tbitte", library.Value("label"));
        Assert.Equal("Zeile 1\nZeile 2", library.Value("notes"));
        Assert.Equal(@"C:\Games", library.Value("unknown"));
        Assert.Equal("-4711", library.Value("contentid"));
        Assert.Null(library.Value("fehlt"));
    }

    [Fact]
    public void Vdf_FirstDuplicateKeyWins()
    {
        var root = VdfReader.Parse("\"a\" \"1\" \"A\" \"2\"");
        Assert.Equal("1", root.Value("a"));
    }

    [Theory]
    [InlineData("\"AppState\"\n{\n\"appid\" \"570\"\n", "Zeile 4")]
    [InlineData("\"AppState\" { \"appid\" \"570\" } }", "Zeile 1")]
    [InlineData("{ \"appid\" \"570\" }", "Zeile 1")]
    [InlineData("\"AppState\"\n{\n\"name\" \"Dota 2\n}", "Zeile 3")]
    [InlineData("\"AppState\" { \"appid\" }", "Zeile 1")]
    public void Vdf_ThrowsOnUnbalancedBraces(string text, string position)
    {
        var error = Assert.Throws<FormatException>(() => VdfReader.Parse(text));
        Assert.Contains(position, error.Message);
    }

    [Fact]
    public void Vdf_RejectsExcessiveNesting()
    {
        var text = string.Concat(Enumerable.Repeat("\"k\" { ", 200)) + string.Concat(Enumerable.Repeat("} ", 200));
        Assert.Throws<FormatException>(() => VdfReader.Parse(text));
    }

    [Fact]
    public void Yaml_ReadsFlatKeysAndIgnoresTheRest()
    {
        var values = SimpleYaml.Parse(Samples.Read("Riot/league_of_legends.live.product_settings.yaml"));

        Assert.Equal("C:/Riot Games/League of Legends", values["product_install_full_path"]);
        Assert.Equal("false", values["should_repair"]);
        Assert.False(values.ContainsKey("locale"));
        Assert.False(values.ContainsKey("settings"));
    }

    [Fact]
    public void Yaml_QuotesAndComments()
    {
        var values = SimpleYaml.Parse("a: 'It''s'\nb: \"say \\\"hi\\\"\"\nc: plain # Kommentar\n# d: nein\n  e: eingerückt\nf:");

        Assert.Equal("It's", values["a"]);
        Assert.Equal("say \"hi\"", values["b"]);
        Assert.Equal("plain", values["c"]);
        Assert.False(values.ContainsKey("d"));
        Assert.False(values.ContainsKey("e"));
        Assert.False(values.ContainsKey("f"));
    }

    [Theory]
    [InlineData("", new string[0])]
    [InlineData("-dx11  -windowed", new[] { "-dx11", "-windowed" })]
    [InlineData("--save \"C:\\Meine Spielstände\\Slot 1\" -v", new[] { "--save", @"C:\Meine Spielstände\Slot 1", "-v" })]
    [InlineData("--name=\"Zwei Worte\" \"\"", new[] { "--name=Zwei Worte", "" })]
    public void CommandLine_SplitsRespectingQuotes(string input, string[] expected) =>
        Assert.Equal(expected, CommandLine.Split(input));

    [Theory]
    [InlineData("c:/program files (x86)/steam/", @"c:\program files (x86)\steam")]
    [InlineData(@"D:\\Spiele\\Steam", @"D:\Spiele\Steam")]
    [InlineData(@"C:\", @"C:\")]
    [InlineData("C:", @"C:\")]
    [InlineData(@"\\nas\spiele\", @"\\nas\spiele")]
    public void WindowsPath_Normalize(string input, string expected) => Assert.Equal(expected, WindowsPath.Normalize(input));

    [Fact]
    public void WindowsPath_PartsAndCombine()
    {
        Assert.Equal(@"C:\Games\Foo\bin\foo.exe", WindowsPath.Combine(@"C:\Games\", "Foo", @"\bin", "foo.exe"));
        Assert.Equal(@"C:\Games", WindowsPath.GetDirectoryName(@"C:\Games\foo.exe"));
        Assert.Equal(@"C:\", WindowsPath.GetDirectoryName(@"C:\Games"));
        Assert.Null(WindowsPath.GetDirectoryName(@"C:\"));
        Assert.Equal("foo.EXE", WindowsPath.GetFileName("C:/Games/foo.EXE"));
        Assert.Equal(".EXE", WindowsPath.GetExtension(@"C:\Games\foo.EXE"));
        Assert.Equal("", WindowsPath.GetExtension(@"C:\Games.d\foo"));
        Assert.Equal("Lunar Client", WindowsPath.GetFileNameWithoutExtension(@"C:\x\Lunar Client.exe"));
        Assert.True(WindowsPath.IsRooted(@"d:\x"));
        Assert.False(WindowsPath.IsRooted(@"bin\x.exe"));
    }

    [Theory]
    [InlineData(@"C:\Games\Foo\foo.exe", @"C:\Games\Foo", true)]
    [InlineData(@"c:/games/foo/bin/x64/foo.exe", @"C:\Games\Foo\", true)]
    [InlineData(@"C:\Games\FooBar\x.exe", @"C:\Games\Foo", false)]
    [InlineData(@"C:\Games\Foo", @"C:\Games\Foo", false)]
    [InlineData(@"D:\x.exe", @"D:\", true)]
    public void WindowsPath_IsUnder(string path, string directory, bool expected) =>
        Assert.Equal(expected, WindowsPath.IsUnder(path, directory));

    [Theory]
    [InlineData(@"C:\Games\Foo", @"c:/games/foo/", true)]
    [InlineData(@"C:\Games\Foo\bin", @"C:\Games\Foo", true)]
    [InlineData(@"C:\Games", @"C:\Games\Foo", false)]
    public void WindowsPath_IsSameOrUnder(string path, string directory, bool expected) =>
        Assert.Equal(expected, WindowsPath.IsSameOrUnder(path, directory));

    [Fact]
    public void WindowsPath_FromDevicePath()
    {
        var drives = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [@"\Device\HarddiskVolume1"] = "E:",
            [@"\Device\HarddiskVolume10"] = "C:",
        };

        Assert.Equal(@"C:\Games\Genshin Impact\GenshinImpact.exe",
            WindowsPath.FromDevicePath(@"\Device\HarddiskVolume10\Games\Genshin Impact\GenshinImpact.exe", drives));
        Assert.Equal(@"E:\spiel.exe", WindowsPath.FromDevicePath(@"\device\harddiskvolume1\spiel.exe", drives));
        Assert.Null(WindowsPath.FromDevicePath(@"\Device\HarddiskVolume3\x.exe", drives));
        Assert.Null(WindowsPath.FromDevicePath(@"\Device\HarddiskVolume1", drives));
    }

    [Theory]
    [InlineData("Dota 2", true)]
    [InlineData("..", false)]
    [InlineData(@"..\Windows", false)]
    [InlineData("a/b", false)]
    [InlineData("C:", false)]
    [InlineData(" ", false)]
    public void WindowsPath_IsPlainName(string name, bool expected) => Assert.Equal(expected, WindowsPath.IsPlainName(name));
}
