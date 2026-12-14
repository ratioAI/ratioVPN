using System.Text.Json;
using System.Text.Json.Serialization;

namespace RatioConsole.Core.Settings;

/// <summary>
/// Liest und schreibt eine JSON-Datei. Geschrieben wird erst in eine temporäre Datei und dann ersetzt, damit ein
/// Stromausfall keine halbe Datei hinterlässt. Eine kaputte Datei wird als .bad aufgehoben und durch Standardwerte ersetzt.
/// </summary>
public sealed class JsonFileStore<T> where T : class, new()
{
    public static readonly JsonSerializerOptions Options = CreateOptions();

    private readonly string _path;

    public JsonFileStore(string path) => _path = path;

    public string FilePath => _path;

    /// <summary>Grund, warum beim letzten Laden die Standardwerte genommen wurden; null, wenn alles gelesen wurde.</summary>
    public string? LastProblem { get; private set; }

    public T Load()
    {
        LastProblem = null;
        if (!File.Exists(_path)) return new T();
        try
        {
            using var stream = File.OpenRead(_path);
            return JsonSerializer.Deserialize<T>(stream, Options) ?? new T();
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            LastProblem = KeepBadCopy(ex.Message);
            return new T();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Gesperrt (Virenscanner, Sicherung) heißt nicht kaputt; deshalb keine .bad-Kopie.
            LastProblem = $"{Path.GetFileName(_path)} war nicht lesbar ({ex.Message}); es gelten die Standardwerte.";
            return new T();
        }
    }

    public void Save(T value)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var temp = _path + ".tmp";
        using (var stream = File.Create(temp))
        {
            JsonSerializer.Serialize(stream, value, Options);
            // Ohne das kann nach einem Stromausfall die Umbenennung auf der Platte stehen, der Inhalt aber noch nicht.
            stream.Flush(flushToDisk: true);
        }
        File.Move(temp, _path, overwrite: true);
    }

    private string KeepBadCopy(string reason)
    {
        string name = Path.GetFileName(_path);
        try
        {
            File.Copy(_path, _path + ".bad", overwrite: true);
            return $"{name} war beschädigt ({reason}) und wurde als .bad aufgehoben.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"{name} war beschädigt ({reason}); die Kopie als .bad schlug fehl ({ex.Message}).";
        }
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        return options;
    }
}
