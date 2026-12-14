namespace RatioConsole.Core.Input;

/// <summary>
/// Macht aus einer Stickstellung eine Richtung. Die Schwelle zum Loslassen liegt unter der zum Auslösen,
/// sonst flackert die Richtung, wenn der Stick genau an der Grenze steht.
/// </summary>
public static class StickDirection
{
    public const double PressThreshold = 0.5;
    public const double ReleaseThreshold = 0.35;

    /// <param name="x">-1 (links) bis 1 (rechts).</param>
    /// <param name="y">-1 (oben) bis 1 (unten), wie SDL es liefert.</param>
    /// <param name="current">Bisher gemeldete Richtung dieses Sticks.</param>
    public static UiAction? From(double x, double y, UiAction? current)
    {
        if (current is { } held && AlongDirection(held, x, y) >= ReleaseThreshold) return held;
        if (Math.Max(Math.Abs(x), Math.Abs(y)) < PressThreshold) return null;
        if (Math.Abs(x) >= Math.Abs(y)) return x > 0 ? UiAction.Right : UiAction.Left;
        return y > 0 ? UiAction.Down : UiAction.Up;
    }

    private static double AlongDirection(UiAction direction, double x, double y) => direction switch
    {
        UiAction.Right => x,
        UiAction.Left => -x,
        UiAction.Down => y,
        UiAction.Up => -y,
        _ => 0,
    };
}
