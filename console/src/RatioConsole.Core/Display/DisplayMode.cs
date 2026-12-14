namespace RatioConsole.Core.Display;

public readonly record struct DisplaySize(int Width, int Height)
{
    public override string ToString() => $"{Width} × {Height}";
}

/// <summary>Ein Modus des Anzeigegeräts: Auflösung in Pixeln und Bildrate in Hz.</summary>
public readonly record struct DisplayMode(int Width, int Height, int RefreshRate)
{
    public DisplaySize Size => new(Width, Height);
}

/// <summary>Auflösungen und Bildraten aus der Modusliste des Anzeigegeräts, so wie die Einstellungen sie zeigen.</summary>
public static class DisplayModeList
{
    /// <summary>Standard der Konsole und der Beamer; gilt, wenn die bisherige Bildrate in der neuen Auflösung fehlt.</summary>
    public const int PreferredRate = 60;

    /// <summary>Jede Auflösung einmal, die kleinste zuerst (links in der Auswahl).</summary>
    public static IReadOnlyList<DisplaySize> Resolutions(IEnumerable<DisplayMode> modes) =>
        modes.Select(m => m.Size)
            .Distinct()
            .OrderBy(s => (long)s.Width * s.Height)
            .ThenBy(s => s.Width)
            .ToList();

    /// <summary>Bildraten einer Auflösung, die niedrigste zuerst.</summary>
    public static IReadOnlyList<int> RefreshRates(IEnumerable<DisplayMode> modes, DisplaySize size) =>
        modes.Where(m => m.Size == size)
            .Select(m => m.RefreshRate)
            .Distinct()
            .Order()
            .ToList();

    /// <summary>Modus für eine neue Auflösung: die bisherige Bildrate, sonst 60 Hz, sonst die höchste; null ohne passenden Modus.</summary>
    public static DisplayMode? WithResolution(IEnumerable<DisplayMode> modes, DisplaySize size, int currentRate)
    {
        var rates = RefreshRates(modes, size);
        if (rates.Count == 0) return null;
        int rate = rates.Contains(currentRate) ? currentRate
            : rates.Contains(PreferredRate) ? PreferredRate
            : rates[^1];
        return new DisplayMode(size.Width, size.Height, rate);
    }
}
