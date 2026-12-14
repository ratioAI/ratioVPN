namespace RatioConsole.Core.Navigation;

public readonly record struct RectD(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public double CenterX => X + Width / 2;
    public double CenterY => Y + Height / 2;
}

public enum NavDirection
{
    Up,
    Down,
    Left,
    Right,
}

/// <summary>
/// Findet das nächste Element in einer Richtung, wie man es mit dem Steuerkreuz erwartet: Elemente auf
/// gleicher Höhe (bzw. in gleicher Spalte) gewinnen vor schräg liegenden, auch wenn diese etwas näher sind.
/// </summary>
public static class SpatialNavigator
{
    /// <summary>Gewicht des seitlichen Versatzes gegenüber dem Abstand in Bewegungsrichtung.</summary>
    public const double OffsetWeight = 2.0;
    /// <summary>Bonus für Elemente, die sich mit dem Ausgangselement quer zur Richtung überlappen.</summary>
    public const double AlignedBonus = 10_000;
    /// <summary>Toleranz für Rundungen beim Layout (in Entwurfspixeln).</summary>
    public const double EdgeTolerance = 1.0;

    /// <returns>Index in <paramref name="candidates"/> oder null, wenn in der Richtung nichts liegt.</returns>
    public static int? FindNext(RectD from, IReadOnlyList<RectD> candidates, NavDirection direction)
    {
        int? best = null;
        double bestScore = double.MaxValue;
        for (int i = 0; i < candidates.Count; i++)
        {
            var candidate = candidates[i];
            if (candidate == from || !LiesInDirection(from, candidate, direction)) continue;
            double score = Score(from, candidate, direction);
            if (score < bestScore)
            {
                bestScore = score;
                best = i;
            }
        }
        return best;
    }

    private static bool LiesInDirection(RectD from, RectD c, NavDirection direction) => direction switch
    {
        NavDirection.Right => c.X >= from.Right - EdgeTolerance && c.CenterX > from.CenterX,
        NavDirection.Left => c.Right <= from.X + EdgeTolerance && c.CenterX < from.CenterX,
        NavDirection.Down => c.Y >= from.Bottom - EdgeTolerance && c.CenterY > from.CenterY,
        NavDirection.Up => c.Bottom <= from.Y + EdgeTolerance && c.CenterY < from.CenterY,
        _ => false,
    };

    private static double Score(RectD from, RectD c, NavDirection direction)
    {
        bool horizontal = direction is NavDirection.Left or NavDirection.Right;
        double gap = direction switch
        {
            NavDirection.Right => c.X - from.Right,
            NavDirection.Left => from.X - c.Right,
            NavDirection.Down => c.Y - from.Bottom,
            _ => from.Y - c.Bottom,
        };
        double offset = horizontal ? Math.Abs(c.CenterY - from.CenterY) : Math.Abs(c.CenterX - from.CenterX);
        bool aligned = horizontal ? Overlaps(from.Y, from.Bottom, c.Y, c.Bottom) : Overlaps(from.X, from.Right, c.X, c.Right);
        double score = Math.Max(0, gap) + OffsetWeight * offset;
        return aligned ? score : score + AlignedBonus;
    }

    private static bool Overlaps(double a1, double a2, double b1, double b2) => a1 < b2 && b1 < a2;
}
