namespace RatioConsole.Core.Settings;

/// <summary>
/// Werte einer Auswahlzeile in fester Reihenfolge mit der gewählten Stelle. Links und rechts gehen einen Schritt und
/// bleiben an den Enden stehen, damit ein gehaltenes Steuerkreuz nicht unbemerkt von 500 ms auf 0 springt.
/// </summary>
public sealed class ChoiceList<T>
{
    public ChoiceList(IReadOnlyList<T> values, int index = 0)
    {
        if (values.Count == 0) throw new ArgumentException("Eine Auswahl braucht mindestens einen Wert.", nameof(values));
        Values = values;
        Index = Math.Clamp(index, 0, values.Count - 1);
    }

    public IReadOnlyList<T> Values { get; }
    public int Index { get; private set; }
    public T Current => Values[Index];

    /// <param name="direction">Größer 0 nach rechts, kleiner 0 nach links.</param>
    public bool CanMove(int direction) => direction switch
    {
        > 0 => Index < Values.Count - 1,
        < 0 => Index > 0,
        _ => false,
    };

    /// <returns>false am Ende der Liste; der Wert bleibt dann stehen.</returns>
    public bool Move(int direction)
    {
        if (!CanMove(direction)) return false;
        Index += Math.Sign(direction);
        return true;
    }
}

public static class ChoiceList
{
    /// <summary>Zahlen von <paramref name="min"/> bis einschließlich <paramref name="max"/> im Abstand <paramref name="step"/>.</summary>
    public static IReadOnlyList<int> Range(int min, int max, int step)
    {
        if (step <= 0) throw new ArgumentOutOfRangeException(nameof(step), "Der Abstand muss positiv sein.");
        var values = new List<int>();
        for (int value = min; value <= max; value += step) values.Add(value);
        return values;
    }

    public static ChoiceList<int> AtNearest(IReadOnlyList<int> values, int value) => AtNearest(values, value, v => v);

    /// <summary>
    /// Auswahl beim gespeicherten Wert oder, wenn es ihn nicht gibt (Datei von Hand geändert, Gerät gewechselt), beim
    /// nächstgelegenen. <paramref name="position"/> legt fest, wo ein Wert auf der Skala liegt; bei Gleichstand gewinnt der linke.
    /// </summary>
    public static ChoiceList<T> AtNearest<T>(IReadOnlyList<T> values, T value, Func<T, double> position)
    {
        var comparer = EqualityComparer<T>.Default;
        for (int i = 0; i < values.Count; i++)
        {
            if (comparer.Equals(values[i], value)) return new ChoiceList<T>(values, i);
        }
        double target = position(value);
        int best = 0;
        for (int i = 1; i < values.Count; i++)
        {
            if (Math.Abs(position(values[i]) - target) < Math.Abs(position(values[best]) - target)) best = i;
        }
        return new ChoiceList<T>(values, best);
    }
}
