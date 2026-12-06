namespace RatioVPN.Core.Diagnostics;

/// <summary>Eintrag für absturz.log: immer mit Version und Windows-Version, damit Meldungen von fremden PCs einzuordnen sind.</summary>
public static class CrashReport
{
    public const string FileName = "absturz.log";

    public static string Format(string version, string windows, DateTime time, string source, string details) =>
        $"===== {time:yyyy-MM-dd HH:mm:ss} · Ratio VPN {version} · {windows} · {source} ====={Environment.NewLine}"
        + DiagnosticsExport.Redact(details.TrimEnd()) + Environment.NewLine + Environment.NewLine;

    /// <summary>Hängt den Eintrag an (Fehler beim Schreiben werden geschluckt – nie ein zweiter Absturz).</summary>
    public static void Append(string directory, string version, string windows, string source, string details)
    {
        try
        {
            Directory.CreateDirectory(directory);
            File.AppendAllText(Path.Combine(directory, FileName), Format(version, windows, DateTime.Now, source, details));
        }
        catch { }
    }
}
