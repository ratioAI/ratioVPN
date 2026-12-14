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
            LastProblem = $"{Path.GetFileName(_path)} war beschädigt ({ex.Message}) und wurde als .bad aufgehoben.";
            File.Copy(_path, _path + ".bad", overwrite: true);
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
        }
        File.Move(temp, _path, overwrite: true);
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
