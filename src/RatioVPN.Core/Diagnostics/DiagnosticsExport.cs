using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace RatioVPN.Core.Diagnostics;

/// <summary>Angaben für info.txt im Diagnose-Paket.</summary>
public sealed record DiagnosticsInfo(string Version, string Windows, string Language, int Tunnels, int ConnectedTunnels,
    int ProgramRules, int AutoRules, bool AutoPilot, bool KillSwitch, string? CaptureError);

/// <summary>
/// „Diagnose exportieren“: Zip mit info.txt und den Protokollen aus dem Datenordner.
/// Nie enthalten: settings*.json, .conf-Dateien, Schlüssel. Webhook-Adressen und schlüsselartige Zeichenketten in
/// den Protokollen werden geschwärzt.
/// </summary>
public static partial class DiagnosticsExport
{
    private const int MaxLogBytes = 2 * 1024 * 1024;
    public const string RedactedWebhook = "[webhook entfernt]";
    public const string RedactedKey = "[schlüssel entfernt]";

    [GeneratedRegex(@"https?://[^\s""']*discord(app)?\.com/api/webhooks/[^\s""']*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WebhookRx();

    // 32 Byte als Base64 = 43 Zeichen + '=' (WireGuard-Schlüssel, PresharedKey)
    [GeneratedRegex(@"(?<![A-Za-z0-9+/])[A-Za-z0-9+/]{43}=", RegexOptions.CultureInvariant)]
    private static partial Regex KeyRx();

    public static string Redact(string text) => KeyRx().Replace(WebhookRx().Replace(text, RedactedWebhook), RedactedKey);

    public static bool IsIncluded(string fileName) =>
        fileName.EndsWith(".log", StringComparison.OrdinalIgnoreCase)
        && !fileName.StartsWith("settings", StringComparison.OrdinalIgnoreCase);

    public static string InfoText(DiagnosticsInfo i, DateTime now) => string.Join(Environment.NewLine, new[]
    {
        "Ratio VPN – Diagnose",
        $"Erstellt: {now:yyyy-MM-dd HH:mm:ss}",
        $"Version: {i.Version}",
        $"Windows: {i.Windows}",
        $"Sprache: {i.Language}",
        $"Verbindungen: {i.Tunnels} (verbunden: {i.ConnectedTunnels})",
        $"Programm-Regeln: {i.ProgramRules}",
        $"Automatik-Regeln: {i.AutoRules} (Automatik {(i.AutoPilot ? "an" : "aus")})",
        $"Kill-Switch: {(i.KillSwitch ? "an" : "aus")}",
        $"Paketumleitung: {(string.IsNullOrEmpty(i.CaptureError) ? "ok" : Redact(i.CaptureError))}",
        "",
        "Enthalten sind nur Protokolle (*.log). Einstellungen, WireGuard-Dateien und Schlüssel sind nicht enthalten.",
        "Die Protokolle können Fenstertitel, Programmpfade, Verbindungsnamen und IP-Adressen von Servern enthalten.",
        "",
    });

    /// <summary>Schreibt das Zip und gibt die Namen der enthaltenen Dateien zurück.</summary>
    public static IReadOnlyList<string> Create(string zipPath, string dataDirectory, DiagnosticsInfo info, DateTime? now = null)
    {
        var names = new List<string>();
        var tmp = zipPath + ".tmp";
        try
        {
        using (var fs = File.Create(tmp))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            Write(zip, "info.txt", InfoText(info, now ?? DateTime.Now));
            names.Add("info.txt");
            if (Directory.Exists(dataDirectory))
                foreach (var file in Directory.EnumerateFiles(dataDirectory).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    var name = Path.GetFileName(file);
                    if (!IsIncluded(name)) continue;
                    string text;
                    try { text = ReadTail(file); }
                    catch (IOException) { continue; }
                    catch (UnauthorizedAccessException) { continue; }
                    Write(zip, name, Redact(text));
                    names.Add(name);
                }
        }
        File.Move(tmp, zipPath, overwrite: true);
        }
        catch
        {
            try { File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
        return names;
    }

    private static void Write(ZipArchive zip, string name, string text)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var w = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        w.Write(text);
    }

    /// <summary>Die letzten 2 MB einer Datei (auch wenn die App gerade hineinschreibt).</summary>
    private static string ReadTail(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        bool cut = fs.Length > MaxLogBytes;
        if (cut) fs.Seek(-MaxLogBytes, SeekOrigin.End);
        using var r = new StreamReader(fs, Encoding.UTF8);
        var text = r.ReadToEnd();
        if (!cut) return text;
        int nl = text.IndexOf('\n');
        return "[…gekürzt…]" + Environment.NewLine + (nl >= 0 ? text[(nl + 1)..] : text);
    }
}
