using System;
using System.Collections.Generic;
using System.Windows;
using RatioConsole.App.Controls;
using RatioConsole.App.Services;
using RatioConsole.App.Shell;
using RatioConsole.App.Windows;
using RatioConsole.Core.Input;

namespace RatioConsole.App.Overlay;

/// <summary>
/// „Bildschirm aus“: schwarzes Fenster und Monitor aus. Jede Controller-Eingabe, eine Taste oder eine Mausbewegung
/// weckt; die weckende Eingabe wird verschluckt, damit sie nicht nebenbei etwas startet.
/// </summary>
public sealed class ScreenBlanker : IActionHandler
{
    private readonly ConsoleContext _context;
    private readonly Window _console;
    private BlankWindow? _window;
    private IntPtr _previousForeground;

    public ScreenBlanker(ConsoleContext context, Window console)
    {
        _context = context;
        _console = console;
    }

    public bool IsBlank => _window is not null;

    public IReadOnlyList<Hint> Hints { get; } = [];

    /// <summary>Ein schwarzer Bildschirm zeigt keine Hinweise, die sich ändern könnten.</summary>
    public event Action? HintsChanged
    {
        add { }
        remove { }
    }

    /// <summary>Der Bildschirm ist wieder an (für den Leerlaufzähler).</summary>
    public event Action? Woke;

    public void Blank()
    {
        if (IsBlank) return;
        _previousForeground = _context.IsDemo ? IntPtr.Zero : Foreground.Capture();
        var window = new BlankWindow();
        window.WakeRequested += Wake;
        ScreenPlacement.Cover(window, _console);
        window.Show();
        _window = window;
        _context.Input.PushModal(this);
        if (_context.IsDemo) return;
        Foreground.BringToFront(window);
        MonitorPower.Off(window);
    }

    /// <summary>
    /// SC_MONITORPOWER schaltet nur einmal ab; schon eine kleine Mausbewegung macht den Bildschirm wieder an, ohne das
    /// schwarze Fenster zu wecken. Solange es steht, geht der Bildschirm deshalb wieder aus.
    /// </summary>
    public void ReassertOff()
    {
        if (_window is not { } window || _context.IsDemo) return;
        MonitorPower.Off(window);
    }

    public void Wake()
    {
        if (_window is not { } window) return;
        _window = null;
        _context.Input.RemoveModal(this);
        if (!_context.IsDemo)
        {
            MonitorPower.On(window);
            InputSender.NudgeMouse();
        }
        window.Close();
        if (!_context.IsDemo && !Foreground.Restore(_previousForeground)) Foreground.BringToFront(_console);
        Woke?.Invoke();
    }

    /// <summary>Jede Aktion weckt nur und wird nicht weitergereicht.</summary>
    public bool HandleAction(UiAction action)
    {
        Wake();
        return false;
    }
}
