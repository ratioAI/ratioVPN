using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using RatioConsole.App.Services;
using RatioConsole.App.Windows;

namespace RatioConsole.App.Overlay;

/// <summary>
/// Öffnet und schließt das Overlay der Home-Taste, auch über Vollbildspielen. Vor dem Öffnen merkt es sich das
/// Fenster im Vordergrund (Spiel, Edge, Explorer) und gibt ihm beim Schließen den Vordergrund zurück.
/// </summary>
public sealed class HomeOverlay
{
    /// <summary>Ein Vollbildspiel braucht einen Moment, bis es wieder vorn ist und die Game Bar es aufnimmt.</summary>
    private static readonly TimeSpan CaptureDelay = TimeSpan.FromMilliseconds(700);

    private readonly ConsoleContext _context;
    private readonly Window _console;
    private readonly SystemActions _actions;
    private OverlayWindow? _window;
    private IntPtr _previousForeground;

    public HomeOverlay(ConsoleContext context, Window console, SystemActions actions)
    {
        _context = context;
        _console = console;
        _actions = actions;
    }

    private bool IsOpen => _window is { IsVisible: true };

    public void Toggle()
    {
        if (IsOpen) Close();
        else Open();
    }

    private void Open()
    {
        _previousForeground = _context.IsDemo ? IntPtr.Zero : Foreground.Capture();
        var window = _window ??= CreateWindow();
        window.Prepare();
        ScreenPlacement.Cover(window, _console);
        window.Show();
        _context.Input.PushModal(window);
        if (_context.IsDemo) window.Activate();
        else Foreground.BringToFront(window);
    }

    /// <summary>B oder Home: Das Fenster, das vorher vorn war, bekommt den Vordergrund zurück.</summary>
    public void Close()
    {
        if (!Hide()) return;
        bool wasConsoleInFront = _previousForeground == new WindowInteropHelper(_console).Handle;
        if (!_context.IsDemo && !wasConsoleInFront && Foreground.Restore(_previousForeground)) return;
        ShowConsole();
    }

    /// <summary>„Zur Konsole“: holt die Konsole auch aus dem Desktop-Modus zurück und zeigt den Startbildschirm.</summary>
    public void ReturnToConsole()
    {
        Hide();
        // Eine Tastatur über dem Spiel würde sonst die Eingaben des Startbildschirms abfangen.
        if (_context.Keyboard.IsSystemKeyboardOpen) _context.Keyboard.HideSystemKeyboard();
        if (!_context.IsDemo && OwnedDialogs.CloseForeign(_console) > 0) _context.Log.Write("Fremden Dialog über der Konsole geschlossen");
        ShowConsole();
        _context.Navigator.GoHome();
    }

    /// <summary>Schließt zuerst, damit die Aktion (Tastatur, Ein/Aus) das Fenster dahinter trifft.</summary>
    public void CloseThen(Action action)
    {
        Close();
        action();
    }

    /// <summary>Screenshot und Clip sollen das Spiel zeigen, nicht das Overlay.</summary>
    public void CloseForCapture(Action capture)
    {
        Close();
        var timer = new DispatcherTimer { Interval = CaptureDelay };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            capture();
        };
        timer.Start();
    }

    public void QuitGame()
    {
        // Das Beenden läuft im Hintergrund weiter (Fenster schließen, nach einer Frist Prozesse beenden).
        _context.Launcher.StopRunningGameAsync().ContinueWith(
            task => _context.Log.Write($"Spiel nicht beendet: {task.Exception?.GetBaseException().Message}"),
            TaskContinuationOptions.OnlyOnFaulted);
        ReturnToConsole();
    }

    public void QuitStreaming()
    {
        _context.StopStreaming?.Invoke().ContinueWith(
            task => _context.Log.Write($"Streaming nicht beendet: {task.Exception?.GetBaseException().Message}"),
            TaskContinuationOptions.OnlyOnFaulted);
        ReturnToConsole();
    }

    private void ShowConsole()
    {
        if (_context.IsDemo) _console.Activate();
        else Foreground.BringToFront(_console);
    }

    private bool Hide()
    {
        if (_window is not { IsVisible: true } window) return false;
        _context.Input.RemoveModal(window);
        window.Hide();
        return true;
    }

    /// <summary>Wird das Fenster doch geschlossen (Alt+F4), baut das nächste Öffnen ein neues.</summary>
    private OverlayWindow CreateWindow()
    {
        var window = new OverlayWindow(_context, this, _actions);
        window.Closed += (_, _) =>
        {
            _context.Input.RemoveModal(window);
            _window = null;
        };
        return window;
    }
}
