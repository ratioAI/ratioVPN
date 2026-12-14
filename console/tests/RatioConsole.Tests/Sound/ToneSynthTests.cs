using System.Buffers.Binary;
using RatioConsole.Core.Sound;

namespace RatioConsole.Tests.Sound;

public class ToneSynthTests
{
    [Theory]
    [InlineData(UiSound.Move)]
    [InlineData(UiSound.Confirm)]
    [InlineData(UiSound.Back)]
    public void ToneSynth_WritesValidWavHeader(UiSound sound)
    {
        var wav = ToneSynth.Render(sound);
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal("WAVE", System.Text.Encoding.ASCII.GetString(wav, 8, 4));
        Assert.Equal(wav.Length - 8, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(4)));
        Assert.Equal(wav.Length - 44, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(40)));
    }

    [Fact]
    public void ToneSynth_StartsAndEndsSilent()
    {
        var wav = ToneSynth.RenderWav([new ToneStep(440, 50)], volume: 0.5);
        Assert.Equal(0, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(44)));
        Assert.Equal(0, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(wav.Length - 2)));
    }
}
