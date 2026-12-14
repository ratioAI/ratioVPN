using System;
using System.IO;
using System.Threading;
using RatioConsole.Core.Diagnostics;
using RatioConsole.Core.Settings;
using RatioConsole.Core.Updates;

namespace RatioConsole.Watchdog;

/// <summary>
/// Wächter und Shell des Kontos „Konsole“: startet Steam, die Autostart-Programme und die Konsole und startet die
/// Konsole nach jedem Ende neu. Ohne Explorer gibt es keinen Autostart, deshalb übernimmt er das.
/// </summary>
internal static class Program
{
    private const string InstanceMutexName = @"Local\RatioConsole.Watchdog";
    private const string LogFileName = "waechter.log";

    private static int Main()
    {
        using var instance = new Mutex(true, InstanceMutexName, out bool isFirst);
        if (!isFirst) return 0;

        var paths = AppPaths.ForCurrentUser();
        paths.EnsureCreated();
        var log = new FileLog(Path.Combine(paths.LogsDirectory, LogFileName));
        AppDomain.CurrentDomain.UnhandledException += (_, args) => log.Write($"Absturz: {args.ExceptionObject}");
        var installed = ConsoleVersion.Of(typeof(Program).Assembly);
        log.Write($"Wächter {installed} gestartet");

        var settings = LoadSettings(paths, log);
        var installDirectory = AppContext.BaseDirectory;
        var keeper = new ConsoleKeeper(installDirectory, log, new ShellRepair(log));

        // Läuft die Konsole schon (Wächter neu gestartet), ist die Sitzung längst eingerichtet.
        var running = ConsoleKeeper.FindRunning();
        if (running is null)
        {
            ApplyPendingUpdate(paths, installDirectory, installed, log);
            Autostart.Run(settings.System ?? new SystemSettings(), log);
        }
        else
        {
            log.Write("Konsole läuft bereits, Wächter übernimmt sie");
        }

        keeper.Run(running);
        log.Write("Sitzung endet, Wächter beendet");
        return 0;
    }

    /// <summary>
    /// Vor dem Start der Konsole, solange keine ihrer Dateien läuft. Der Wächter selbst läuft danach aus dem Ordner
    /// .old weiter; seine neue Version startet mit der nächsten Anmeldung.
    /// </summary>
    private static void ApplyPendingUpdate(AppPaths paths, string installDirectory, ConsoleVersion installed, FileLog log)
    {
        try
        {
            if (UpdateInstaller.CleanUp(installDirectory) is { } problem) log.Write(problem);
            var staged = StagedUpdate.TryGetPending(paths.UpdatesDirectory, installed);
            if (staged is null) return;
            log.Write($"Update {staged.Manifest.Version} wird eingespielt");
            log.Write(UpdateInstaller.Apply(staged, installDirectory).Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Ein unlesbarer Update-Ordner darf den Start der Konsole nicht verhindern.
            log.Write($"Update nicht eingespielt: {ex.Message}");
        }
    }

    private static ConsoleSettings LoadSettings(AppPaths paths, FileLog log)
    {
        var store = new JsonFileStore<ConsoleSettings>(paths.SettingsFile);
        try
        {
            var settings = store.Load();
            if (store.LastProblem is { } problem) log.Write(problem);
            return settings;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"Einstellungen nicht lesbar, Standardwerte gelten: {ex.Message}");
            return new ConsoleSettings();
        }
    }
}
