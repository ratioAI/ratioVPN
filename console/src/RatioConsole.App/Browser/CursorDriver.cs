using System;
using System.Windows;
using System.Windows.Media;
using RatioConsole.App.Services;
using RatioConsole.App.Windows;
using RatioConsole.Core.Input;

namespace RatioConsole.App.Browser;

/// <summary>
/// Linker Stick als Maus, rechter Stick als Mausrad, einmal pro Bild. Die Kurve aus <see cref="CursorMotion"/> gilt für
/// 1080p und wird mit der Fensterhöhe skaliert; Bruchteile von Pixeln und Zeilen werden gesammelt, damit langsame
/// Bewegungen nicht verloren gehen.
/// </summary>
internal sealed class CursorDriver
{
    private const double DesignHeight = 1080;
    /// <summary>Windows scrollt je Raste drei Zeilen.</summary>
    private const int LinesPerNotch = 3;
    private const double MaxFrameSeconds = 0.1;

    private readonly IPadHub _pads;
    private readonly Func<Rect> _screenBounds;
    private readonly Func<bool> _canMove;
    private readonly CursorHaloWindow _halo = new();
    private TimeSpan _lastFrame;
    private double _restX;
    private double _restY;
    private double _restLines;
    private bool _isRunning;

    /// <param name="screenBounds">Fensterfläche in Bildschirmpixeln; der Zeiger bleibt darin.</param>
    /// <param name="canMove">false, solange etwas anderes die Eingaben bekommt (Overlay, Tastatur über Spielen).</param>
    public CursorDriver(IPadHub pads, Func<Rect> screenBounds, Func<bool> canMove)
    {
        _pads = pads;
        _screenBounds = screenBounds;
        _canMove = canMove;
    }

    /// <param name="start">Startpunkt in Bildschirmpixeln, falls der Zeiger außerhalb des Fensters steht.</param>
    public void Start(Point start, double stageScale)
    {
        if (_isRunning) return;
        _isRunning = true;
        _lastFrame = TimeSpan.Zero;
        _restX = _restY = _restLines = 0;
        var (x, y) = InputSender.GetCursor();
        if (!_screenBounds().Contains(x, y)) InputSender.SetCursor((int)start.X, (int)start.Y);
        _halo.ShowScaled(stageScale);
        CompositionTarget.Rendering += OnRendering;
    }

    public void Stop()
    {
        if (!_isRunning) return;
        _isRunning = false;
        CompositionTarget.Rendering -= OnRendering;
        _halo.Hide();
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        double dt = _lastFrame == TimeSpan.Zero ? 0 : Math.Min((now - _lastFrame).TotalSeconds, MaxFrameSeconds);
        _lastFrame = now;
        if (!_canMove())
        {
            _halo.Visibility = Visibility.Hidden;
            return;
        }
        _halo.Visibility = Visibility.Visible;
        var bounds = _screenBounds();
        var sticks = _pads.ReadSticks();
        MoveCursor(sticks, dt, bounds);
        Scroll(sticks, dt);
        var (x, y) = InputSender.GetCursor();
        _halo.MoveTo(x, y);
    }

    private void MoveCursor(StickState sticks, double dt, Rect bounds)
    {
        var (dx, dy) = CursorMotion.Step(sticks.LeftX, sticks.LeftY, dt);
        if (dx == 0 && dy == 0) return;
        double scale = bounds.Height / DesignHeight;
        _restX += dx * scale;
        _restY += dy * scale;
        int stepX = (int)_restX, stepY = (int)_restY;
        if (stepX == 0 && stepY == 0) return;
        _restX -= stepX;
        _restY -= stepY;
        var (x, y) = InputSender.GetCursor();
        int nextX = (int)Math.Clamp(x + stepX, bounds.Left, bounds.Right - 1);
        int nextY = (int)Math.Clamp(y + stepY, bounds.Top, bounds.Bottom - 1);
        InputSender.SetCursor(nextX, nextY);
    }

    /// <summary>Stick nach unten scrollt nach unten; beim Mausrad ist nach unten negativ.</summary>
    private void Scroll(StickState sticks, double dt)
    {
        _restLines += CursorMotion.ScrollLines(sticks.RightY, dt);
        int lines = (int)_restLines;
        if (lines == 0) return;
        _restLines -= lines;
        InputSender.Wheel(-lines * InputSender.WheelDelta / LinesPerNotch);
    }
}
