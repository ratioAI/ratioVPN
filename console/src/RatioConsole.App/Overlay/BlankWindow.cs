using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace RatioConsole.App.Overlay;

/// <summary>
/// Schwarzes Vollbild über allem, solange der Bildschirm aus ist. Tastendruck, Klick oder eine echte Mausbewegung
/// melden das Aufwachen; kleine Zuckungen beim Ein- und Ausschalten des Bildschirms zählen nicht.
/// </summary>
internal sealed class BlankWindow : Window
{
    /// <summary>So weit muss die Maus wandern (geräteunabhängige Pixel), damit es als Absicht zählt.</summary>
    private const double WakeDistance = 8;

    private Point? _restingMouse;

    public BlankWindow()
    {
        Title = "Ratio Console";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        ShowInTaskbar = false;
        Background = Brushes.Black;
        Cursor = Cursors.None;
    }

    public event Action? WakeRequested;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var position = e.GetPosition(this);
        if (_restingMouse is not { } resting)
        {
            _restingMouse = position;
            return;
        }
        if ((position - resting).Length > WakeDistance) WakeRequested?.Invoke();
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        e.Handled = true;
        WakeRequested?.Invoke();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        e.Handled = true;
        if (IsModifier(e.Key == Key.System ? e.SystemKey : e.Key)) return;
        WakeRequested?.Invoke();
    }

    /// <summary>
    /// Foreground.BringToFront tippt Alt an, um den Vordergrund zu bekommen; dieser Tastendruck landet erst danach
    /// in diesem Fenster und darf es nicht gleich wieder wecken.
    /// </summary>
    private static bool IsModifier(Key key) =>
        key is Key.LeftAlt or Key.RightAlt or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;
}
