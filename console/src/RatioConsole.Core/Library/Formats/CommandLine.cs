using System.Text;

namespace RatioConsole.Core.Library.Formats;

/// <summary>
/// Zerlegt eine Argumentzeile in eine Liste für ProcessStartInfo.ArgumentList. Anführungszeichen fassen Leerzeichen
/// zusammen; Backslashes bleiben immer stehen, weil hier meist Windows-Pfade stehen.
/// </summary>
public static class CommandLine
{
    public static IReadOnlyList<string> Split(string? arguments)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(arguments)) return result;

        var current = new StringBuilder();
        bool inQuotes = false;
        bool hasToken = false;
        foreach (char c in arguments)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
                hasToken = true;
            }
            else if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (hasToken) result.Add(current.ToString());
                current.Clear();
                hasToken = false;
            }
            else
            {
                current.Append(c);
                hasToken = true;
            }
        }
        if (hasToken) result.Add(current.ToString());
        return result;
    }
}
