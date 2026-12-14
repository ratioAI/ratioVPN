using System.IO.Compression;

namespace RatioConsole.Core.Updates;

public enum InstallOutcome
{
    Installed,
    /// <summary>Das Paket ist beschädigt oder unvollständig und wurde gelöscht; die alte Version bleibt.</summary>
    Discarded,
    /// <summary>Das Tauschen ging nicht (Datei gesperrt); alles ist zurückgebaut, der nächste Start versucht es wieder.</summary>
    Postponed,
    /// <summary>
    /// Auch der Rückbau scheiterte an einzelnen Einträgen. Programmordner, .old und .new bleiben, wie sie sind, bis
    /// setup-console.ps1 die Konsole neu einrichtet.
    /// </summary>
    RollbackIncomplete,
    /// <summary>Die neue Version lief nie lange genug; die alte aus .old ist zurück.</summary>
    RolledBack,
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

    /// <summary>Nur ein Administrator startet sie; im Programmordner, den das Konto ändern darf, hätten sie nichts zu suchen.</summary>
    private static readonly string[] AdminOnlyFiles = ["*.ps1", "Autologon64.exe"];

    private const string NewSuffix = ".new";
    private const string OldSuffix = ".old";
    /// <summary>Datei neben dem Programmordner: Die neue Version hat sich noch nicht bewährt, .old bleibt als Rückweg.</summary>
    private const string UnconfirmedSuffix = ".unconfirmed";
    /// <summary>Datei neben dem Programmordner: Ein Rückbau blieb unvollständig, nichts darf mehr automatisch tauschen.</summary>
    private const string IncompleteSuffix = ".incomplete";
    private const string IncompleteHint = "setup-console.ps1 erneut ausführen, es richtet alle Dateien neu ein";

    public static InstallResult Apply(StagedUpdate update, string installDirectory) => Apply(update, installDirectory, MoveEntry);

    /// <summary>Holt die alte Version zurück, solange sich die neue nicht bewährt hat.</summary>
    public static InstallResult RollBack(string installDirectory) => RollBack(installDirectory, MoveEntry);

    /// <summary>true, solange die zuletzt eingespielte Version noch nie lange genug lief.</summary>
    public static bool IsUnconfirmed(string installDirectory) => File.Exists(Trim(installDirectory) + UnconfirmedSuffix);

    /// <summary>Die neue Version lief lange genug; beim nächsten Start darf .old weg. Liefert den Grund, falls das nicht ging.</summary>
    public static string? Confirm(string installDirectory)
    {
        try
        {
            File.Delete(Trim(installDirectory) + UnconfirmedSuffix);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"Vermerk {UnconfirmedSuffix} nicht gelöscht: {ex.Message}";
        }
    }

    /// <summary>Löscht Reste eines früheren Updates; liefert den Grund, falls das nicht ging oder nicht gehen darf.</summary>
    public static string? CleanUp(string installDirectory)
    {
        var install = Trim(installDirectory);
        if (File.Exists(install + IncompleteSuffix))
            return $"Ein Update-Rückbau ist unvollständig, die alten Dateien liegen in {install + OldSuffix}: {IncompleteHint}";
        try
        {
            if (!File.Exists(install + UnconfirmedSuffix)) DeleteIfExists(install + OldSuffix);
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
        var install = Trim(installDirectory);
        var fresh = install + NewSuffix;
        var version = update.Manifest.Version;
        if (File.Exists(install + IncompleteSuffix))
            return new InstallResult(InstallOutcome.RollbackIncomplete, $"Update {version} nicht eingespielt: {IncompleteHint}");
        if (Unpack(update, fresh) is { } problem)
            return new InstallResult(InstallOutcome.Discarded, $"Update {version} verworfen: {problem}{RemoveLeftovers(fresh, update)}");
        SwapFailure? failure;
        try
        {
            failure = Swap(install, fresh, install + OldSuffix, move);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new InstallResult(InstallOutcome.Postponed, $"Update {version} verschoben, alte Version bleibt: {ex.Message}{RemoveLeftovers(fresh)}");
        }
        if (failure is null)
            return new InstallResult(InstallOutcome.Installed, $"Update {version} eingespielt{MarkUnconfirmed(install)}{RemoveLeftovers(fresh, update)}");
        if (failure.Stuck.Count > 0) return Incomplete(install, $"Update {version}", failure);
        return new InstallResult(InstallOutcome.Postponed, $"Update {version} verschoben, alte Version bleibt: {failure.Reason}{RemoveLeftovers(fresh)}");
    }

    /// <summary>Tauscht .old zurück in den Programmordner; die verworfene Version landet in .new und geht beim nächsten Start.</summary>
    internal static InstallResult RollBack(string installDirectory, Action<string, string> move)
    {
        var install = Trim(installDirectory);
        var old = install + OldSuffix;
        if (!Directory.Exists(old) || File.Exists(install + IncompleteSuffix))
            return new InstallResult(InstallOutcome.Postponed, "Keine alte Version zum Zurückholen");
        SwapFailure? failure;
        try
        {
            failure = Swap(install, old, install + NewSuffix, move);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new InstallResult(InstallOutcome.Postponed, $"Alte Version nicht zurückgeholt: {ex.Message}");
        }
        if (failure is { Stuck.Count: > 0 }) return Incomplete(install, "Zurückholen der alten Version", failure);
        if (failure is not null) return new InstallResult(InstallOutcome.Postponed, $"Alte Version nicht zurückgeholt: {failure.Reason}");
        var leftover = Confirm(install) is { } problem ? $" ({problem})" : "";
        return new InstallResult(InstallOutcome.RolledBack, $"Alte Version zurückgeholt, die neue lief nie lange genug{leftover}");
    }

    internal static void MoveEntry(string from, string to)
    {
        if (Directory.Exists(from)) Directory.Move(from, to);
        else File.Move(from, to);
    }

    private static string Trim(string installDirectory) => Path.TrimEndingDirectorySeparator(installDirectory);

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
            foreach (var pattern in AdminOnlyFiles)
                foreach (var file in Directory.EnumerateFiles(fresh, pattern)) File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return ex.Message;
        }
        var missing = RequiredFiles.FirstOrDefault(name => !File.Exists(Path.Combine(fresh, name)));
        return missing is null ? null : $"{missing} fehlt im Paket";
    }

    /// <summary>
    /// Alte Einträge nach <paramref name="old"/>, neue hinein; scheitert ein Schritt, wird in umgekehrter Reihenfolge
    /// zurückgebaut. Liefert null bei Erfolg.
    /// </summary>
    private static SwapFailure? Swap(string install, string fresh, string old, Action<string, string> move)
    {
        DeleteIfExists(old);
        Directory.CreateDirectory(old);
        var movedOut = new List<string>();
        var movedIn = new List<string>();
        try
        {
            MoveAll(install, old, move, movedOut);
            MoveAll(fresh, install, move, movedIn);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Beide Durchgänge laufen ganz, damit ein gesperrter Eintrag nicht den Rückbau aller übrigen verhindert.
            var stuck = MoveBack(install, fresh, move, movedIn);
            stuck.AddRange(MoveBack(old, install, move, movedOut));
            return new SwapFailure(ex.Message, stuck);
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

    /// <returns>Die Einträge, die nicht zurück konnten, mit Grund.</returns>
    private static List<string> MoveBack(string from, string to, Action<string, string> move, List<string> moved)
    {
        var stuck = new List<string>();
        for (int i = moved.Count - 1; i >= 0; i--)
        {
            try
            {
                move(Path.Combine(from, moved[i]), Path.Combine(to, moved[i]));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                stuck.Add($"{moved[i]} ({ex.Message})");
            }
        }
        return stuck;
    }

    /// <summary>Lässt alles liegen, wie es ist, und sperrt weitere automatische Tausche, bis die Konsole neu eingerichtet ist.</summary>
    private static InstallResult Incomplete(string install, string step, SwapFailure failure)
    {
        var message = $"{step} gescheitert ({failure.Reason}), Rückbau unvollständig: {string.Join(", ", failure.Stuck)}. "
            + $"Alte Dateien liegen in {install + OldSuffix}; {IncompleteHint}";
        try
        {
            File.WriteAllText(install + IncompleteSuffix, message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            message += $" (Vermerk nicht geschrieben: {ex.Message})";
        }
        return new InstallResult(InstallOutcome.RollbackIncomplete, message);
    }

    /// <summary>Bis die neue Version eine Weile lief, bleibt .old als Rückweg; der Wächter bestätigt oder holt sie zurück.</summary>
    private static string MarkUnconfirmed(string install)
    {
        try
        {
            File.WriteAllText(install + UnconfirmedSuffix, "");
            return "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $" (ohne Rückweg, Vermerk nicht geschrieben: {ex.Message})";
        }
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

    private sealed record SwapFailure(string Reason, List<string> Stuck);
}
