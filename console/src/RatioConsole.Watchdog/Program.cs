using RatioConsole.Core.Diagnostics;
using RatioConsole.Core.Settings;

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
        log.Write("Wächter gestartet");

        var settings = LoadSettings(paths, log);
        var installDirectory = AppContext.BaseDirectory;
        var keeper = new ConsoleKeeper(installDirectory, log, new ShellRepair(log));

        // Läuft die Konsole schon (Wächter neu gestartet), ist die Sitzung längst eingerichtet.
        var running = ConsoleKeeper.FindRunning();
        if (running is null) Autostart.Run(settings.System ?? new SystemSettings(), log);
        else log.Write("Konsole läuft bereits, Wächter übernimmt sie");

        keeper.Run(running);
        log.Write("Sitzung endet, Wächter beendet");
        return 0;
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
