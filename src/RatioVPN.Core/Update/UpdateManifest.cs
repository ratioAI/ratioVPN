using System.Text;
using System.Text.Json;

namespace RatioVPN.Core.Update;

/// <summary>Inhalt von latest.json: beschreibt den Installer eines Releases.</summary>
public sealed record UpdateManifest(SemVer Version, string Installer, string Sha256, string NotesDe, string NotesEn, SemVer MinVersion)
{
    public const string FileName = "latest.json";
    public const string SignatureFileName = "latest.json.sig";

    public string Notes(string language) => language == "de" ? NotesDe : NotesEn;

    /// <summary>Liest latest.json streng: fehlende oder unplausible Felder führen zu FormatException.</summary>
    public static UpdateManifest Parse(ReadOnlySpan<byte> utf8)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(utf8.ToArray()); }
        catch (JsonException ex) { throw new FormatException("latest.json ist kein gültiges JSON.", ex); }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new FormatException("latest.json: Objekt erwartet.");
            string Text(string name, bool required = true)
            {
                if (root.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.String) return e.GetString()!;
                if (required) throw new FormatException($"latest.json: Feld '{name}' fehlt.");
                return "";
            }
            if (!SemVer.TryParse(Text("version"), out var version)) throw new FormatException("latest.json: 'version' ungültig.");
            var installer = Text("installer");
            if (!IsSafeFileName(installer)) throw new FormatException("latest.json: 'installer' muss ein einfacher Dateiname sein.");
            var sha = Text("sha256").ToLowerInvariant();
            if (sha.Length != 64 || !sha.All(Uri.IsHexDigit)) throw new FormatException("latest.json: 'sha256' ungültig.");
            var minText = Text("minVersion", required: false);
            SemVer min = default;
            if (minText.Length > 0 && !SemVer.TryParse(minText, out min)) throw new FormatException("latest.json: 'minVersion' ungültig.");
            return new UpdateManifest(version, installer, sha, Text("notes_de", false), Text("notes_en", false), min);
        }
    }

    /// <summary>Nur ein Dateiname mit .exe – kein Pfad, kein Laufwerk, keine Sonderzeichen.</summary>
    public static bool IsSafeFileName(string name) =>
        name.Length is > 4 and <= 100
        && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')
        && !name.Contains("..") && name[0] != '.';

    public byte[] ToUtf8()
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteString("version", Version.ToString());
            w.WriteString("installer", Installer);
            w.WriteString("sha256", Sha256);
            w.WriteString("notes_de", NotesDe);
            w.WriteString("notes_en", NotesEn);
            w.WriteString("minVersion", MinVersion == default ? "" : MinVersion.ToString());
            w.WriteEndObject();
        }
        ms.Write(Encoding.UTF8.GetBytes("\n"));
        return ms.ToArray();
    }
}
