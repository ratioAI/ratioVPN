using System.Text.Json;
using RatioConsole.Core.Diagnostics;
using RatioConsole.Core.Library.Scanners;
using RatioConsole.Core.Settings;

namespace RatioConsole.Core.Library;

/// <summary>
/// Findet das Cover eines Spiels: eigenes Cover, Cover des Scanners, Steam-Cache, eigener Cache, zuletzt SteamGridDB
/// (Steam-Spiele über ihre App-ID, andere über den Titel).
/// Fremde Orte liest es über <see cref="IFileSystemReader"/>, den eigenen Cache-Ordner direkt.
/// </summary>
public sealed class CoverResolver : ICoverSource
{
    /// <summary>So lange wird nach einem erfolglosen Versuch nicht erneut gesucht, um SteamGridDB nicht bei jedem Start zu fragen.</summary>
    public static readonly TimeSpan NotFoundLifetime = TimeSpan.FromDays(7);

    private const string NotFoundExtension = ".none";
    private const string SteamCoverName = "library_600x900";
    private static readonly string[] CachedExtensions = [".jpg", ".png", ".webp"];

    private readonly IFileSystemReader _files;
    private readonly IRegistryReader _registry;
    private readonly AppPaths _paths;
    private readonly SteamGridDbClient _steamGridDb;
    private readonly TimeProvider _time;
    private readonly FileLog _log;

    public CoverResolver(IFileSystemReader files, IRegistryReader registry, AppPaths paths, SteamGridDbClient steamGridDb,
        TimeProvider time, FileLog log)
    {
        _files = files;
        _registry = registry;
        _paths = paths;
        _steamGridDb = steamGridDb;
        _time = time;
        _log = log;
    }

    /// <summary>Dateiname im Cache: alles außer a–z, 0–9 und „-“ wird „_“.</summary>
    internal static string SafeId(string gameId) =>
        string.Concat(gameId.Select(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' ? c : '_'));

    /// <summary>Nur lokale Quellen, ohne Netz; schnell genug für den ersten Aufbau der Oberfläche.</summary>
    public string? FindLocal(GameEntry game, GameUserData data) =>
        ExistingFile(data.CustomCover)
        ?? ExistingFile(game.CoverPath)
        ?? FindSteamCover(game.SteamAppId)
        ?? FindCached(game.Id);

    public async Task<string?> ResolveAsync(GameEntry game, GameUserData data, CancellationToken cancellationToken)
    {
        if (FindLocal(game, data) is { } local) return local;
        // Feste Programme tragen eigene Namen wie „Haupt-PC“; eine Titelsuche fände dazu irgendein fremdes Spiel.
        if (game.Source == GameSource.Extra) return null;
        if (!_steamGridDb.HasKey || HasRecentNotFoundMarker(game.Id)) return null;

        try
        {
            var image = ScanInput.IsDigits(game.SteamAppId)
                ? await _steamGridDb.FindCoverForSteamAppAsync(game.SteamAppId, cancellationToken)
                : await _steamGridDb.FindCoverAsync(game.Title, cancellationToken);
            if (image is not null) return SaveToCache(game.Id, image);
            WriteNotFoundMarker(game.Id);
            return null;
        }
        catch (Exception ex) when (IsTransient(ex, cancellationToken))
        {
            // Ohne Markierung: Netz oder Laufwerk sind beim nächsten Versuch vielleicht wieder da.
            _log.Write($"Cover für {game.Id} nicht geladen: {ex.Message}");
            return null;
        }
    }

    /// <summary>Netzfehler, Zeitüberschreitung (Abbruch ohne Anforderung des Aufrufers) und Schreibfehler im Cache.</summary>
    private static bool IsTransient(Exception exception, CancellationToken cancellationToken) =>
        exception is HttpRequestException or JsonException or IOException or UnauthorizedAccessException ||
        (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested);

    private string? ExistingFile(string? path) => !string.IsNullOrWhiteSpace(path) && _files.FileExists(path) ? path : null;

    private string? FindSteamCover(string? appId)
    {
        if (!ScanInput.IsDigits(appId)) return null;
        var steam = SteamScanner.FindSteamDirectory(_registry);
        if (steam is null) return null;

        var cache = WindowsPath.Combine(steam, "appcache", "librarycache");
        var appFolder = WindowsPath.Combine(cache, appId);
        return ExistingFile(WindowsPath.Combine(appFolder, SteamCoverName + ".jpg"))
            ?? FindInSubfolders(appFolder, SteamCoverName + ".*")
            ?? ExistingFile(WindowsPath.Combine(cache, $"{appId}_{SteamCoverName}.jpg"));
    }

    /// <summary>Neuere Steam-Versionen legen das Bild in einen Unterordner mit Hash-Namen.</summary>
    private string? FindInSubfolders(string folder, string pattern)
    {
        if (!_files.DirectoryExists(folder)) return null;
        return _files.EnumerateDirectories(folder)
            .Order(StringComparer.OrdinalIgnoreCase)
            .SelectMany(subfolder => _files.EnumerateFiles(subfolder, pattern))
            .FirstOrDefault();
    }

    private string? FindCached(string gameId)
    {
        var baseName = Path.Combine(_paths.CoversDirectory, SafeId(gameId));
        return CachedExtensions.Select(extension => baseName + extension).FirstOrDefault(File.Exists);
    }

    private string NotFoundMarker(string gameId) => Path.Combine(_paths.CoversDirectory, SafeId(gameId) + NotFoundExtension);

    private bool HasRecentNotFoundMarker(string gameId)
    {
        var marker = NotFoundMarker(gameId);
        return File.Exists(marker) && _time.GetUtcNow().UtcDateTime - File.GetLastWriteTimeUtc(marker) < NotFoundLifetime;
    }

    private void WriteNotFoundMarker(string gameId)
    {
        Directory.CreateDirectory(_paths.CoversDirectory);
        var marker = NotFoundMarker(gameId);
        File.WriteAllText(marker, "");
        File.SetLastWriteTimeUtc(marker, _time.GetUtcNow().UtcDateTime);
    }

    /// <summary>Erst in eine eigene temporäre Datei, dann umbenennen, damit nie ein halbes Bild im Cache liegt.</summary>
    private string SaveToCache(string gameId, CoverImage image)
    {
        Directory.CreateDirectory(_paths.CoversDirectory);
        var target = Path.Combine(_paths.CoversDirectory, SafeId(gameId) + image.Extension);
        var temp = $"{target}.{Guid.NewGuid():N}.tmp";
        File.WriteAllBytes(temp, image.Data);
        File.Move(temp, target, overwrite: true);
        File.Delete(NotFoundMarker(gameId));
        return target;
    }
}
