namespace RatioConsole.Core.Diagnostics;

/// <summary>
/// Einfaches Protokoll in eine Textdatei. Ab 1 MB wird die Datei zu .old umbenannt, damit das Protokoll auf einem
/// PC, der monatelang läuft, nicht unbegrenzt wächst.
/// </summary>
public sealed class FileLog
{
    public const long MaxBytes = 1024 * 1024;

    private readonly string _path;
    private readonly object _lock = new();

    public FileLog(string path) => _path = path;

    public string FilePath => _path;

    public void Write(string message)
    {
        lock (_lock)
        {
            try
            {
                RotateIfTooLarge();
                File.AppendAllText(_path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
            }
            catch (IOException)
            {
                // Ein volles oder gesperrtes Laufwerk darf die Konsole nicht beenden; die Meldung geht dann verloren.
            }
            catch (UnauthorizedAccessException)
            {
                // Wie oben: Protokollieren ist nie wichtiger als Weiterlaufen.
            }
        }
    }

    private void RotateIfTooLarge()
    {
        var info = new FileInfo(_path);
        if (!info.Exists || info.Length < MaxBytes) return;
        File.Move(_path, _path + ".old", overwrite: true);
    }
}
