using System.Text;
using RatioConsole.Core.Updates;

namespace RatioConsole.Tests.Updates;

public class ConsoleUpdateManifestTests
{
    internal const string Hash = "9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08";

    internal static byte[] Json(string version = "0.2.0", string zip = "RatioConsole-win-x64.zip", string sha256 = Hash) =>
        Encoding.UTF8.GetBytes($$"""{ "version": "{{version}}", "zip": "{{zip}}", "sha256": "{{sha256}}" }""");

    [Fact]
    public void Manifest_ReadsAllFields()
    {
        var manifest = ConsoleUpdateManifest.Parse(Json(sha256: Hash.ToUpperInvariant()));

        Assert.Equal(ConsoleVersion.Parse("0.2.0"), manifest.Version);
        Assert.Equal("RatioConsole-win-x64.zip", manifest.Zip);
        Assert.Equal(Hash, manifest.Sha256);
    }

    [Theory]
    [InlineData("../RatioConsole-win-x64.zip")]
    [InlineData("..\\\\RatioConsole-win-x64.zip")]
    [InlineData("C:\\\\Temp\\\\RatioConsole.zip")]
    [InlineData("updates/RatioConsole.zip")]
    [InlineData(".zip")]
    [InlineData(".hidden.zip")]
    [InlineData("RatioConsole..zip")]
    [InlineData("RatioConsole.exe")]
    [InlineData("Ratio Console.zip")]
    [InlineData("")]
    public void Manifest_RejectsUnsafeZipName(string zip)
    {
        Assert.Throws<FormatException>(() => ConsoleUpdateManifest.Parse(Json(zip: zip)));
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a0")]
    [InlineData("9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a0g")]
    public void Manifest_RejectsBadHash(string sha256)
    {
        Assert.Throws<FormatException>(() => ConsoleUpdateManifest.Parse(Json(sha256: sha256)));
    }

    [Theory]
    [InlineData("""{ "version": "0.2.0", "zip": "RatioConsole-win-x64.zip" }""")]
    [InlineData("""{ "version": 2, "zip": "RatioConsole-win-x64.zip", "sha256": "x" }""")]
    [InlineData("""[ "0.2.0" ]""")]
    [InlineData("""{ "version": "zwei", "zip": "RatioConsole-win-x64.zip", "sha256": "9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08" }""")]
    [InlineData("kein json")]
    public void Manifest_RejectsMissingOrWrongFields(string json)
    {
        Assert.Throws<FormatException>(() => ConsoleUpdateManifest.Parse(Encoding.UTF8.GetBytes(json)));
    }
}
