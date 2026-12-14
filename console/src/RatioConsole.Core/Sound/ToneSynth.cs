using System.Buffers.Binary;

namespace RatioConsole.Core.Sound;

public enum UiSound
{
    Move,
    Confirm,
    Back,
}

public readonly record struct ToneStep(double Frequency, int DurationMs);

/// <summary>
/// Erzeugt die kurzen Klänge der Oberfläche als WAV im Speicher. So braucht die Konsole keine Klangdateien,
/// und Lautstärke oder Tonhöhe lassen sich an einer Stelle ändern.
/// </summary>
public static class ToneSynth
{
    public const int SampleRate = 44_100;
    private const int FadeMs = 4;
    private const int WavHeaderSize = 44;

    public static byte[] Render(UiSound sound) => sound switch
    {
        UiSound.Move => RenderWav([new ToneStep(1320, 14)], volume: 0.10),
        UiSound.Confirm => RenderWav([new ToneStep(660, 40), new ToneStep(990, 60)], volume: 0.16),
        UiSound.Back => RenderWav([new ToneStep(880, 35), new ToneStep(587, 50)], volume: 0.14),
        _ => throw new ArgumentOutOfRangeException(nameof(sound)),
    };

    /// <summary>16 Bit, mono. Jeder Ton wird kurz ein- und ausgeblendet, sonst knackt es.</summary>
    public static byte[] RenderWav(IReadOnlyList<ToneStep> steps, double volume)
    {
        int totalSamples = steps.Sum(s => s.DurationMs * SampleRate / 1000);
        var wav = new byte[WavHeaderSize + totalSamples * 2];
        WriteHeader(wav, totalSamples);
        int offset = WavHeaderSize;
        int fadeSamples = FadeMs * SampleRate / 1000;
        foreach (var step in steps)
        {
            int samples = step.DurationMs * SampleRate / 1000;
            for (int i = 0; i < samples; i++)
            {
                double envelope = Math.Min(1, Math.Min(i, samples - 1 - i) / (double)fadeSamples);
                double value = Math.Sin(2 * Math.PI * step.Frequency * i / SampleRate) * volume * envelope;
                BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(offset), (short)(value * short.MaxValue));
                offset += 2;
            }
        }
        return wav;
    }

    private static void WriteHeader(byte[] wav, int totalSamples)
    {
        var span = wav.AsSpan();
        int dataBytes = totalSamples * 2;
        "RIFF"u8.CopyTo(span);
        BinaryPrimitives.WriteInt32LittleEndian(span[4..], 36 + dataBytes);
        "WAVE"u8.CopyTo(span[8..]);
        "fmt "u8.CopyTo(span[12..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(span[20..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(span[22..], 1);
        BinaryPrimitives.WriteInt32LittleEndian(span[24..], SampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(span[28..], SampleRate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(span[32..], 2);
        BinaryPrimitives.WriteInt16LittleEndian(span[34..], 16);
        "data"u8.CopyTo(span[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[40..], dataBytes);
    }
}
