using RatioConsole.Core.Audio;

namespace RatioConsole.Tests.Audio;

public sealed class EqualizerApoFileTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ratioconsole-tests-" + Guid.NewGuid().ToString("N"));

    public EqualizerApoFileTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string DelayFile => Path.Combine(_root, EqualizerApoFile.FileName);

    [Fact]
    public void EqApo_WritesDelayLine()
    {
        // Das Setup-Skript legt die Datei an; ein längerer alter Inhalt darf keinen Rest hinterlassen.
        File.WriteAllText(DelayFile, "Delay: 1500 ms\r\n# alter Kommentar\r\n");

        EqualizerApoFile.Write(DelayFile, 120);

        Assert.Equal("Delay: 120 ms\r\n", File.ReadAllText(DelayFile));
    }

    [Theory]
    [InlineData(-40, "Delay: 0 ms\r\n")]
    [InlineData(0, "Delay: 0 ms\r\n")]
    [InlineData(2000, "Delay: 2000 ms\r\n")]
    [InlineData(5000, "Delay: 2000 ms\r\n")]
    public void EqApo_ClampsRange(int delayMs, string expected) =>
        Assert.Equal(expected, EqualizerApoFile.Render(delayMs));

    [Fact]
    public void EqApo_DoesNotCreateMissingFile()
    {
        // Ohne Datei ist Equalizer APO nicht eingerichtet; anlegen dürfte das Konto sie im Config-Ordner ohnehin nicht.
        Assert.ThrowsAny<IOException>(() => EqualizerApoFile.Write(DelayFile, 80));
        Assert.False(File.Exists(DelayFile));
    }
}
