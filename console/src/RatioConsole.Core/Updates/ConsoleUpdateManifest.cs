using System.Text.Json;

namespace RatioConsole.Core.Updates;

/// <summary>
/// Inhalt von console-latest.json: <c>{ "version": "0.2.0", "zip": "RatioConsole-win-x64.zip", "sha256": "…" }</c>.
/// Die Datei ist signiert; erst nach der Prüfung der Signatur wird sie gelesen.
/// </summary>
public sealed record ConsoleUpdateManifest(ConsoleVersion Version, string Zip, string Sha256)
{
    private const int Sha256HexLength = 64;
    private const int MaxZipNameLength = 100;
    private const string ZipExtension = ".zip";

    /// <exception cref="FormatException">Ein Feld fehlt oder ist unplausibel.</exception>
    public static ConsoleUpdateManifest Parse(ReadOnlySpan<byte> utf8Json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(utf8Json.ToArray());
        }
        catch (JsonException ex)
        {
            throw new FormatException("console-latest.json ist kein gültiges JSON.", ex);
        }
        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new FormatException("console-latest.json: Objekt erwartet.");
            if (!ConsoleVersion.TryParse(Text(root, "version"), out var version)) throw new FormatException("console-latest.json: „version“ ist ungültig.");
            var zip = Text(root, "zip");
            if (!IsSafeZipName(zip)) throw new FormatException("console-latest.json: „zip“ muss ein einfacher Dateiname auf .zip sein.");
            var sha = Text(root, "sha256").ToLowerInvariant();
            if (sha.Length != Sha256HexLength || !sha.All(char.IsAsciiHexDigit)) throw new FormatException("console-latest.json: „sha256“ ist ungültig.");
            return new ConsoleUpdateManifest(version, zip, sha);
        }
    }

    /// <summary>Nur ein Dateiname: kein Pfad, kein Laufwerk, keine Sonderzeichen, die beim Entpacken etwas bedeuten.</summary>
    public static bool IsSafeZipName(string name) =>
        name.Length is > 4 and <= MaxZipNameLength
        && name.EndsWith(ZipExtension, StringComparison.OrdinalIgnoreCase)
        && name[0] != '.'
        && !name.Contains("..", StringComparison.Ordinal)
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');

    private static string Text(JsonElement root, string name)
    {
        if (root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String) return value.GetString() ?? "";
        throw new FormatException($"console-latest.json: Feld „{name}“ fehlt.");
    }
}
