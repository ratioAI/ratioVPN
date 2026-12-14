namespace RatioConsole.Core.Audio;

/// <summary>Lautstärke in Schritten von 5 % und ihre Anzeige als Balken mit 20 Segmenten (ein Segment je Schritt).</summary>
public static class VolumeSteps
{
    public const int StepPercent = 5;
    public const int Segments = 100 / StepPercent;

    /// <summary>Nächster Schritt nach oben (direction &gt; 0) oder unten; krumme Werte rasten auf das 5-%-Raster ein.</summary>
    public static int Next(int percent, int direction)
    {
        int clamped = Math.Clamp(percent, 0, 100);
        int below = clamped / StepPercent * StepPercent;
        int next = direction > 0 ? below + StepPercent
            : below == clamped ? below - StepPercent
            : below;
        return Math.Clamp(next, 0, 100);
    }

    /// <summary>Leuchtende Segmente; jede hörbare Lautstärke zeigt mindestens eins.</summary>
    public static int LitSegments(int percent)
    {
        int clamped = Math.Clamp(percent, 0, 100);
        if (clamped == 0) return 0;
        return Math.Max(1, (int)Math.Round(clamped / (double)StepPercent, MidpointRounding.AwayFromZero));
    }
}
