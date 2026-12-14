using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using RatioConsole.Core.Diagnostics;
using RatioConsole.Core.Watchdog;

namespace RatioConsole.Watchdog;

/// <summary>
/// Startet die Konsole aus dem eigenen Ordner und nach jedem Ende wieder, bis Windows die Sitzung beendet.
/// Startet sie gar nicht, öffnet er einmal den Explorer, damit der PC ohne Konsole bedienbar bleibt.
/// </summary>
internal sealed class ConsoleKeeper
{
    public const string ConsoleFileName = "RatioConsole.exe";
    private const string ConsoleProcessName = "RatioConsole";
    private const int FailedStartsBeforeExplorer = 3;

    private readonly string _installDirectory;
    private readonly FileLog _log;
    private readonly ShellRepair _shell;
    private readonly RestartPolicy _policy = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly DateTimeOffset _epoch = DateTimeOffset.UtcNow;
    private int _failedStarts;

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
            if (console is not null) WaitForExit(console);
            _policy.RecordExit(Now());
            _shell.RepairAfterConsoleExit();
            if (Session.IsEnding) return;

            var delay = _policy.NextDelay(Now());
            if (delay > RestartPolicy.NormalDelay) _log.Write($"Konsole endet wiederholt, nächster Start in {delay.TotalSeconds:0} s");
            Thread.Sleep(delay);
            if (Session.IsEnding) return;
            console = StartConsole();
        }
    }

    /// <summary>Monotone Zeit, damit eine Uhrumstellung die Zählung der Abstürze nicht verfälscht.</summary>
    private DateTimeOffset Now() => _epoch + _clock.Elapsed;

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
            _failedStarts = 0;
            _log.Write("Konsole gestartet");
            return process;
        }
        catch (Win32Exception ex)
        {
            _failedStarts++;
            _log.Write($"Konsole nicht gestartet: {ex.Message}");
            if (_failedStarts == FailedStartsBeforeExplorer) StartExplorer();
            return null;
        }
    }

    private void WaitForExit(Process console)
    {
        using (console)
        {
            console.WaitForExit();
            _log.Write($"Konsole beendet, Exit-Code {ExitCodeOf(console)}");
        }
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

    private void StartExplorer()
    {
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        try
        {
            using var process = Process.Start(new ProcessStartInfo(explorer) { UseShellExecute = false });
            _log.Write("Explorer als Notlösung gestartet");
        }
        catch (Win32Exception ex)
        {
            _log.Write($"Explorer nicht gestartet: {ex.Message}");
        }
    }
}
