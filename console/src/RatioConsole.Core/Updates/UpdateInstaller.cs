using System.IO.Compression;

namespace RatioConsole.Core.Updates;

public enum InstallOutcome
{
    Installed,
    /// <summary>Das Paket ist beschädigt oder unvollständig und wurde gelöscht; die alte Version bleibt.</summary>
    Discarded,
    /// <summary>Das Tauschen ging nicht (Datei gesperrt); alles ist zurückgebaut, der nächste Start versucht es wieder.</summary>
    Postponed,
}

public sealed record InstallResult(InstallOutcome Outcome, string Message);

/// <summary>
/// Spielt ein abgelegtes Update ein: Paket erneut gegen den SHA-256 prüfen, neben dem Programmordner entpacken und die
/// Einträge tauschen. Getauscht wird Eintrag für Eintrag statt des ganzen Ordners, weil Windows einen Ordner mit einer
/// laufenden exe darin (dem Wächter selbst) nicht zuverlässig umbenennt; die laufende exe lässt sich dagegen verschieben.
/// </summary>
public static class UpdateInstaller
{
    public static readonly IReadOnlyList<string> RequiredFiles = ["RatioConsole.exe", "RatioConsole.Watchdog.exe"];

    private const string NewSuffix = ".new";
    private const string OldSuffix = ".old";

    public static InstallResult Apply(StagedUpdate update, string installDirectory) => Apply(update, installDirectory, MoveEntry);

    /// <summary>Löscht Reste eines früheren Updates; liefert den Grund, falls das nicht ging.</summary>
    public static string? CleanUp(string installDirectory)
    {
        var install = Path.TrimEndingDirectorySeparator(installDirectory);
        try
        {
            DeleteIfExists(install + OldSuffix);
            DeleteIfExists(install + NewSuffix);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"Reste eines Updates nicht gelöscht: {ex.Message}";
        }
    }

    internal static InstallResult Apply(StagedUpdate update, string installDirectory, Action<string, string> move)
    {
        var install = Path.TrimEndingDirectorySeparator(installDirectory);
        var fresh = install + NewSuffix;
        var version = update.Manifest.Version;
        if (Unpack(update, fresh) is { } problem)
            return new InstallResult(InstallOutcome.Discarded, $"Update {version} verworfen: {problem}{RemoveLeftovers(fresh, update)}");
        try
        {
            Swap(install, fresh, install + OldSuffix, move);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new InstallResult(InstallOutcome.Postponed, $"Update {version} verschoben, alte Version bleibt: {ex.Message}{RemoveLeftovers(fresh)}");
        }
        return new InstallResult(InstallOutcome.Installed, $"Update {version} eingespielt{RemoveLeftovers(fresh, update)}");
    }

    internal static void MoveEntry(string from, string to)
    {
        if (Directory.Exists(from)) Directory.Move(from, to);
        else File.Move(from, to);
    }

    /// <summary>Prüft und entpackt das Paket; liefert den Grund, falls es nicht taugt.</summary>
    private static string? Unpack(StagedUpdate update, string fresh)
    {
        try
        {
            using (var zip = File.OpenRead(update.ZipPath))
            {
                if (!UpdateVerifier.MatchesHash(zip, update.Manifest.Sha256)) return "Prüfsumme passt nicht";
            }
            DeleteIfExists(fresh);
            // ExtractToDirectory weist Einträge ab, die aus dem Zielordner hinausführen würden.
            ZipFile.ExtractToDirectory(update.ZipPath, fresh);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return ex.Message;
        }
        var missing = RequiredFiles.FirstOrDefault(name => !File.Exists(Path.Combine(fresh, name)));
        return missing is null ? null : $"{missing} fehlt im Paket";
    }

    /// <summary>Alte Einträge nach .old, neue hinein; scheitert ein Schritt, wird alles in umgekehrter Reihenfolge zurückgebaut.</summary>
    private static void Swap(string install, string fresh, string old, Action<string, string> move)
    {
        DeleteIfExists(old);
        Directory.CreateDirectory(old);
        var movedOut = new List<string>();
        var movedIn = new List<string>();
        try
        {
            MoveAll(install, old, move, movedOut);
            MoveAll(fresh, install, move, movedIn);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MoveBack(install, fresh, move, movedIn);
            MoveBack(old, install, move, movedOut);
            throw;
        }
    }

    private static void MoveAll(string from, string to, Action<string, string> move, List<string> moved)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(from).ToList())
        {
            var name = Path.GetFileName(entry);
            move(entry, Path.Combine(to, name));
            moved.Add(name);
        }
    }

    private static void MoveBack(string from, string to, Action<string, string> move, List<string> moved)
    {
        for (int i = moved.Count - 1; i >= 0; i--) move(Path.Combine(from, moved[i]), Path.Combine(to, moved[i]));
    }

    /// <summary>Räumt das Entpackte und, falls angegeben, die abgelegten Updates weg; Reste entfernt der nächste Start.</summary>
    private static string RemoveLeftovers(string fresh, StagedUpdate? update = null)
    {
        try
        {
            DeleteIfExists(fresh);
            if (update is not null) StagedUpdate.RemoveAll(update.UpdatesDirectory);
            return "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $" (Aufräumen unvollständig: {ex.Message})";
        }
    }

    private static void DeleteIfExists(string folder)
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }
}
