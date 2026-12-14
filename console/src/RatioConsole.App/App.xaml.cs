using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using RatioConsole.App.Input;
using RatioConsole.App.Services;
using RatioConsole.App.Shell;
using RatioConsole.App.Windows;
using RatioConsole.Core.Diagnostics;
using RatioConsole.Core.Settings;

namespace RatioConsole.App;

/// <summary>
/// Start der Konsole. Nur eine Instanz pro Benutzer: eine zweite holt die laufende nach vorn.
/// Unbehandelte Fehler werden protokolliert und beenden das Programm, damit der Wächter neu startet.
/// </summary>
public partial class App : Application
{
    private const string InstanceMutexName = @"Local\RatioConsole.Instance";
    private const string ShowEventName = @"Local\RatioConsole.Show";

    private Mutex? _instance;
    private EventWaitHandle? _showEvent;
    private ControllerService? _controller;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _instance = new Mutex(true, InstanceMutexName, out bool first);
        if (!first)
        {
            if (EventWaitHandle.TryOpenExisting(ShowEventName, out var show)) show.Set();
            Shutdown();
            return;
        }

        bool demo = e.Args.Contains("--demo");
        bool windowed = e.Args.Contains("--fenster");
        var paths = AppPaths.ForCurrentUser();
        paths.EnsureCreated();
        var log = new FileLog(Path.Combine(paths.LogsDirectory, "konsole.log"));
        DispatcherUnhandledException += (_, args) => log.Write($"Absturz: {args.Exception}");
        AppDomain.CurrentDomain.UnhandledException += (_, args) => log.Write($"Absturz: {args.ExceptionObject}");

        var store = new JsonFileStore<ConsoleSettings>(paths.SettingsFile);
        var settings = store.Load();
        if (store.LastProblem is { } problem) log.Write(problem);

        _controller = new ControllerService(Dispatcher, log, settings.Input);
        var context = Composition.Create(paths, settings, store, log, _controller, demo);
        context.RestartControllers = _controller.Restart;
        var window = new MainWindow(context, windowed);
        MainWindow = window;
        Composition.Attach(context, window);
        window.Show();
        _controller.Start();
        WatchForSecondInstance(window);
        log.Write("Konsole gestartet");
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _controller?.Dispose();
        _showEvent?.Dispose();
        _instance?.Dispose();
        base.OnExit(e);
    }

    private void WatchForSecondInstance(Window window)
    {
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        var thread = new Thread(() =>
        {
            // BringToFront statt Activate, weil die Konsole im Desktop-Modus minimiert ist.
            while (_showEvent.WaitOne()) Dispatcher.BeginInvoke(new Action(() => Foreground.BringToFront(window)));
        })
        { IsBackground = true, Name = "Zweite Instanz" };
        thread.Start();
    }
}
