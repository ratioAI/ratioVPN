namespace RatioConsole.Core.Input;

/// <summary>
/// Stick als Maus: kleine Ausschläge bewegen sehr fein, voller Ausschlag schnell. Die Werte sind für 1080p
/// gewählt und werden von der Oberfläche mit der tatsächlichen Auflösung skaliert.
/// </summary>
public static class CursorMotion
{
    public const double Deadzone = 0.15;
    public const double MaxPixelsPerSecond = 1600;
    public const double Curve = 2.2;
    public const double MaxScrollLinesPerSecond = 40;

    /// <summary>Verschiebung in Pixeln für einen Zeitschritt.</summary>
    public static (double Dx, double Dy) Step(double x, double y, double dtSeconds)
    {
        double magnitude = Math.Sqrt(x * x + y * y);
        if (magnitude < Deadzone || dtSeconds <= 0) return (0, 0);
        double speed = MaxPixelsPerSecond * Shaped(magnitude);
        return (x / magnitude * speed * dtSeconds, y / magnitude * speed * dtSeconds);
    }

    /// <summary>Scrollzeilen (positiv = nach unten) für einen Zeitschritt; Bruchteile sammelt der Aufrufer.</summary>
    public static double ScrollLines(double y, double dtSeconds)
    {
        double magnitude = Math.Abs(y);
        if (magnitude < Deadzone || dtSeconds <= 0) return 0;
        return Math.Sign(y) * MaxScrollLinesPerSecond * Shaped(magnitude) * dtSeconds;
    }

    private static double Shaped(double magnitude)
    {
        double normalized = Math.Min(1, (magnitude - Deadzone) / (1 - Deadzone));
        return Math.Pow(normalized, Curve);
    }
}
