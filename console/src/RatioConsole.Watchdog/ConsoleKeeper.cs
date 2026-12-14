using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using RatioConsole.Core.Diagnostics;
using RatioConsole.Core.Updates;
using RatioConsole.Core.Watchdog;

namespace RatioConsole.Watchdog;

/// <summary>
/// Startet die Konsole aus dem eigenen Ordner und nach jedem Ende wieder, bis Windows die Sitzung beendet.
/// Startet sie gar nicht oder stürzt sie gleich wieder ab, holt er nach einem Update die alte Version zurück und
/// öffnet sonst einmal den Explorer, damit der PC ohne Konsole bedienbar bleibt.
/// </summary>
internal sealed class ConsoleKeeper
{
    public const string ConsoleFileName = "RatioConsole.exe";
    private const string ConsoleProcessName = "RatioConsole";

    /// <summary>Läuft die Konsole nach einem Update so lange, hat sich die neue Version bewährt.</summary>
    private static readonly TimeSpan UpdateProvenAfter = TimeSpan.FromMinutes(2);

    private readonly string _installDirectory;
    private readonly FileLog _log;
    private readonly ShellRepair _shell;
    private readonly RestartPolicy _policy = new();
    private readonly StartFailureCounter _failures = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly DateTimeOffset _epoch = DateTimeOffset.UtcNow;

    public ConsoleKeeper(string installDirectory, FileLog log, ShellRepair shell)
    {
        _installDirectory = installDirectory;
        _log = log;
        _shell = shell;
    }

    /// <summary>Eine Konsole dieser Sitzung, die schon läuft, z. B. wenn der Wächter selbst neu gestartet wurde.</summary>
    public static Process? FindRunning()
    {
        using var self = Process.GetCurrentProcess();
        Process? found = null;
        foreach (var process in Process.GetProcessesByName(ConsoleProcessName))
        {
            if (found is null && process.SessionId == self.SessionId) found = process;
            else process.Dispose();
        }
        return found;
    }

    /// <summary>Kehrt erst zurück, wenn Windows abmeldet oder herunterfährt.</summary>
    public void Run(Process? alreadyRunning)
    {
        var console = alreadyRunning ?? StartConsole();
        while (true)
        {
            if (console is not null) Watch(console);
            _policy.RecordExit(Now());
            _shell.RepairAfterConsoleExit();
            if (Session.IsEnding) return;

            var delay = _policy.NextDelay(Now());
            if (delay > RestartPolicy.NormalDelay) _log.Write($"Konsole endet wiederholt, nächster Start in {delay.TotalSeconds:0} s");
            Thread.Sleep(delay);
            if (Session.IsEnding) return;
            console = TakeOverRunning() ?? StartConsole();
        }
    }

    /// <summary>Monotone Zeit, damit eine Uhrumstellung die Zählung der Abstürze nicht verfälscht.</summary>
    private DateTimeOffset Now() => _epoch + _clock.Elapsed;

    /// <summary>
    /// Eine Konsole, die jemand anders gestartet hat (etwa über die Verknüpfung im Desktop-Modus), wird übernommen.
    /// Eine zweite Instanz würde sofort enden und die erste dabei nach vorn holen, vor ein laufendes Spiel.
    /// </summary>
    private Process? TakeOverRunning()
    {
        var running = FindRunning();
        if (running is not null) _log.Write("Konsole läuft bereits, Wächter übernimmt sie");
        return running;
    }

    private Process? StartConsole()
    {
        var start = new ProcessStartInfo(Path.Combine(_installDirectory, ConsoleFileName))
        {
            UseShellExecute = false,
            WorkingDirectory = _installDirectory,
        };
        try
        {
            var process = Process.Start(start);
            _log.Write("Konsole gestartet");
            return process;
        }
        catch (Win32Exception ex)
        {
            _log.Write($"Konsole nicht gestartet: {ex.Message}");
            if (_failures.RecordFailedStart()) OnStartsFailing();
            return null;
        }
    }

    /// <summary>Wartet auf das Ende der Konsole; nach einem Update gilt sie als bewährt, sobald sie lange genug lief.</summary>
    private void Watch(Process console)
    {
        using (console)
        {
            var started = Now();
            if (!console.WaitForExit(UpdateProvenAfter))
            {
                ConfirmUpdate();
                console.WaitForExit();
            }
            _log.Write($"Konsole beendet, Exit-Code {ExitCodeOf(console)}");
            if (_failures.RecordExit(Now() - started)) OnStartsFailing();
        }
    }

    private void ConfirmUpdate()
    {
        if (!UpdateInstaller.IsUnconfirmed(_installDirectory)) return;
        _log.Write(UpdateInstaller.Confirm(_installDirectory) ?? "Update hat sich bewährt, die alte Version geht beim nächsten Start");
    }

    /// <summary>Nach einem Update ist die alte Version der bessere Rückweg; ohne sie bleibt nur der Explorer.</summary>
    private void OnStartsFailing()
    {
        if (UpdateInstaller.IsUnconfirmed(_installDirectory))
        {
            var result = UpdateInstaller.RollBack(_installDirectory);
            _log.Write(result.Message);
            if (result.Outcome == InstallOutcome.RolledBack)
            {
                _failures.Reset();
                return;
            }
        }
        StartExplorer();
    }

    private static string ExitCodeOf(Process process)
    {
        try
        {
            int code = process.ExitCode;
            return string.Create(CultureInfo.InvariantCulture, $"{code} (0x{code:X8})");
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            // Bei einer übernommenen Konsole darf der Wächter den Code nicht immer lesen; das Ende zählt trotzdem.
            return "unbekannt";
        }
    }

    /// <summary>Taskleiste und Startmenü gibt es nur, solange der Shell-Wert beim Start des Explorers auf ihn zeigt.</summary>
    private void StartExplorer()
    {
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        bool isShellSwitched = _shell.TrySwitchToExplorer();
        try
        {
            using var process = Process.Start(new ProcessStartInfo(explorer) { UseShellExecute = false });
            _log.Write("Explorer als Notlösung gestartet");
            if (isShellSwitched) Thread.Sleep(ShellRepair.ExplorerReadDelay);
        }
        catch (Win32Exception ex)
        {
            _log.Write($"Explorer nicht gestartet: {ex.Message}");
        }
        finally
        {
            if (isShellSwitched) _shell.RepairAfterConsoleExit();
        }
    }
}
