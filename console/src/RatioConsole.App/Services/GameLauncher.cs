using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using RatioConsole.App.Shell;
using RatioConsole.App.Theme;
using RatioConsole.App.Windows;
using RatioConsole.Core.Library;

namespace RatioConsole.App.Services;

/// <summary>
/// Startet Spiele und verfolgt sie jede Sekunde über die Prozessliste. Endet ein Spiel, zählt es die Spielzeit und holt
/// die Konsole nach vorn, damit niemand eine Maus braucht. Alles läuft auf dem UI-Thread, nur die Liste entsteht im Hintergrund.
/// </summary>
public sealed class GameLauncher : IGameLauncher
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    /// <summary>So lange bekommt ein Spiel nach „Fenster schließen“ zum Speichern, bevor es hart beendet wird.</summary>
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(5);

    private readonly ConsoleContext _context;
    private readonly DispatcherTimer _timer;
    private LaunchSession? _session;
    private bool _isPolling;

    public GameLauncher(ConsoleContext context)
    {
        _context = context;
        _timer = new DispatcherTimer { Interval = PollInterval };
        _timer.Tick += OnTick;
    }

    /// <summary>Fenster, das nach dem Spiel wieder nach vorn kommt; gesetzt, sobald es existiert.</summary>
    public Window? Window { get; set; }

    public GameEntry? RunningGame => _session?.Game;
    public DateTimeOffset? RunningSince => _session?.LaunchedAt;

    public event Action? RunningGameChanged;

    public Task LaunchAsync(GameEntry game)
    {
        if (_session?.Game.Id == game.Id)
        {
            // Ein zweiter Start desselben Spiels öffnet bei vielen Spielen eine zweite Instanz.
            _context.Navigator.ShowToast("Läuft bereits", Icons.Play);
            return Task.CompletedTask;
        }
        if (!TryStart(game, out int? processId)) return Task.CompletedTask;

        // Ein neues Spiel ersetzt die alte Sitzung, sonst bliebe eine hängende Erkennung für immer stehen.
        if (_session is { } previous) SavePlayTime(previous);
        _session = new LaunchSession(game, processId, Environment.ProcessId, DateTimeOffset.Now);
        _timer.Start();
        _context.Navigator.ShowToast($"„{game.Title}“ startet", Icons.Play);
        RunningGameChanged?.Invoke();
        return Task.CompletedTask;
    }

    public async Task StopRunningGameAsync()
    {
        if (_session is not { } session) return;
        var running = await Task.Run(ProcessSnapshot.Take);
        foreach (var process in session.ProcessesToClose(running)) TryCloseMainWindow(process.Id);

        await Task.Delay(CloseTimeout);
        if (_session != session) return;
        var remaining = await Task.Run(ProcessSnapshot.Take);
        foreach (var process in session.ProcessesToKill(remaining)) Kill(process);
        if (_session == session) EndSession(shouldReturnToConsole: true);
    }

    private bool TryStart(GameEntry game, out int? processId)
    {
        processId = null;
        try
        {
            using var process = Process.Start(CreateStartInfo(game.Launch));
            processId = process?.Id;
            _context.Log.Write($"Gestartet: {game.Id} ({game.Launch.Target})");
            return true;
        }
        catch (Win32Exception ex)
        {
            _context.Log.Write($"Start von {game.Id} fehlgeschlagen ({ex.NativeErrorCode}): {ex.Message}");
            _context.Navigator.ShowToast("Start fehlgeschlagen", Icons.Warning, ToastKind.Error);
            return false;
        }
    }

    /// <summary>URIs und Verknüpfungen öffnet die Shell; Programme bekommen ihre Argumente einzeln, nie als Befehlszeile.</summary>
    private static ProcessStartInfo CreateStartInfo(LaunchTarget launch)
    {
        if (launch.Kind == LaunchKind.Uri) return new ProcessStartInfo(launch.Target) { UseShellExecute = true };
        var start = new ProcessStartInfo(launch.Target) { UseShellExecute = false, WorkingDirectory = launch.WorkingDirectory ?? "" };
        foreach (var argument in launch.Arguments) start.ArgumentList.Add(argument);
        return start;
    }

    private async void OnTick(object? sender, EventArgs e)
    {
        if (_isPolling || _session is not { } session) return;
        _isPolling = true;
        try
        {
            var snapshot = await Task.Run(ProcessSnapshot.Take);
            if (_session != session) return;
            int? foreground = Foreground.ForegroundProcessId();
            if (session.Update(snapshot, foreground, DateTimeOffset.Now) == SessionState.Ended)
                EndSession(session.ShouldReturnToConsole(foreground));
        }
        finally
        {
            _isPolling = false;
        }
    }

    /// <param name="shouldReturnToConsole">False, wenn nie ein Spiel lief und ein Launcher noch vorn ist und bedient wird.</param>
    private void EndSession(bool shouldReturnToConsole)
    {
        if (_session is not { } session) return;
        _session = null;
        _timer.Stop();
        SavePlayTime(session);
        _context.Log.Write($"Beendet: {session.Game.Id}");
        if (shouldReturnToConsole && Window is { } window) Foreground.BringToFront(window);
        RunningGameChanged?.Invoke();
    }

    private void SavePlayTime(LaunchSession session) => _context.Library.Update(session.Game.Id, session.RecordPlayTime);

    private static bool TryCloseMainWindow(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.CloseMainWindow();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // Der Prozess ist schon weg; genau das sollte passieren.
            return false;
        }
    }

    private void Kill(ProcessInfo info)
    {
        try
        {
            using var process = Process.GetProcessById(info.Id);
            process.Kill(entireProcessTree: true);
            _context.Log.Write($"Hart beendet: {info.Path}");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            _context.Log.Write($"Schon beendet: {info.Path}");
        }
        catch (Exception ex) when (ex is Win32Exception or AggregateException or NotSupportedException)
        {
            _context.Log.Write($"Nicht beendet: {info.Path}: {ex.Message}");
        }
    }
}
