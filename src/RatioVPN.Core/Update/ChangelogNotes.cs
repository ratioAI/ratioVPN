namespace RatioVPN.Core.Update;

/// <summary>
/// Liest die Hinweise zu einer Version aus CHANGELOG.md: Abschnitt „## [3.0.0] …“ (für 3.0.0-beta.2 ersatzweise
/// der Abschnitt der fertigen Version). Deutsche Hinweise = Aufzählungspunkte, englische = Zeilen nach „EN:“.
/// Mit „### Details“ enden die Hinweise: Details stehen für Leser des Changelogs dort, in der App nur die Hauptpunkte.
/// </summary>
public static class ChangelogNotes
{
    public static (string De, string En) Extract(string changelog, SemVer version, int maxLength = 700)
    {
        var lines = changelog.Replace("\r\n", "\n").Split('\n');
        var section = Section(lines, version.ToString());
        if (section.Count == 0 && version.IsPrerelease) section = Section(lines, new SemVer(version.Major, version.Minor, version.Patch).ToString());
        var de = new List<string>();
        var en = new List<string>();
        bool english = false;
        foreach (var raw in section)
        {
            var line = raw.Trim();
            if (line.StartsWith("EN:", StringComparison.OrdinalIgnoreCase)) { english = true; line = line[3..].Trim(); }
            else if (line.StartsWith("###"))
            {
                if (IsDetailsHeading(line)) break;
                english = false;
                continue;
            }
            if (line.Length == 0) continue;
            (english ? en : de).Add(line);
        }
        return (Cut(string.Join("\n", de), maxLength), Cut(string.Join("\n", en), maxLength));
    }

    private static bool IsDetailsHeading(string line) =>
        line.TrimStart('#').Trim().Equals("Details", StringComparison.OrdinalIgnoreCase);

    private static List<string> Section(string[] lines, string version)
    {
        var result = new List<string>();
        bool inside = false;
        foreach (var line in lines)
        {
            if (line.StartsWith("## "))
            {
                if (inside) break;
                inside = line.StartsWith($"## [{version}]", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (inside) result.Add(line);
        }
        return result;
    }

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..(max - 1)].TrimEnd() + "…";
}
