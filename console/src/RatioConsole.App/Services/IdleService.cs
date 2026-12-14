using System;
using System.Windows;
using System.Windows.Threading;
using RatioConsole.App.Overlay;
using RatioConsole.App.Windows;
using RatioConsole.Core.Power;

namespace RatioConsole.App.Services;

/// <summary>
/// Schaltet den Bildschirm nach der eingestellten Zeit ohne Eingabe im Menü aus. Controller-Eingaben meldet der
/// InputRouter, Maus und Tastatur liest Windows mit; nicht in der Vorschau und nicht mit „--demo“.
/// </summary>
public sealed class IdleService
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(30);

    private readonly ConsoleContext _context;
    private readonly Window _console;
    private readonly ScreenBlanker _blanker;
    private readonly IdleWatch _watch;
    private readonly DispatcherTimer _timer = new() { Interval = CheckInterval };

    public IdleService(ConsoleContext context, Window console, ScreenBlanker blanker)
    {
        _context = context;
        _console = console;
        _blanker = blanker;
        _watch = new IdleWatch(context.Settings.Power, DateTimeOffset.Now);
        _timer.Tick += (_, _) => Check();
        context.Input.AnyInput += Touch;
        blanker.Woke += Touch;
    }

    public void Start() => _timer.Start();

    private void Touch() => _watch.Touch(DateTimeOffset.Now);

    private void Check()
    {
        var now = DateTimeOffset.Now;
        _watch.Touch(now - SystemIdle.SinceLastInput());
        if (_blanker.IsBlank) return;
        bool isDue = _watch.ShouldBlank(now,
            isGameRunning: _context.Launcher.RunningGame is not null,
            isStreaming: _context.IsStreaming() || IsBrowserInFront(),
            isConsoleInFront: Foreground.IsForeground(_console));
        if (isDue) _blanker.Blank();
    }

    /// <summary>Im Browser läuft oft ein Video (YouTube TV, Twitch) ohne Eingabe; das ist kein Menü, das schwarz werden darf.</summary>
    private bool IsBrowserInFront() => _context.Navigator.CurrentPage is Pages.BrowserPage && _context.Navigator.CurrentSheet is null;
}
