using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace RatioConsole.App.Controls;

/// <summary>
/// Der Fokus „Sucher“: vier Eckklammern, die dem fokussierten Element folgen. Sie gleiten weich hinterher,
/// statt zu springen, und folgen auch Kacheln, die gerade in eine Reihe hineinrollen.
/// </summary>
public sealed class Viewfinder : FrameworkElement
{
    public const double Outset = 10;
    public const double BracketLength = 26;
    public const double Thickness = 4;
    /// <summary>Zeitkonstante der Nachführung; nach etwa drei davon sitzt der Sucher.</summary>
    public const double FollowSeconds = 0.045;

    /// <summary>Elemente mit diesem Wert bekommen den Sucher; Listen und Tasten zeigen den Fokus selbst.</summary>
    public static readonly DependencyProperty IsTargetProperty = DependencyProperty.RegisterAttached(
        "IsTarget", typeof(bool), typeof(Viewfinder), new FrameworkPropertyMetadata(false));

    public static bool GetIsTarget(DependencyObject element) => (bool)element.GetValue(IsTargetProperty);
    public static void SetIsTarget(DependencyObject element, bool value) => element.SetValue(IsTargetProperty, value);

    private readonly Pen _pen;
    private FrameworkElement? _stage;
    private FrameworkElement? _target;
    private Rect _frame = Rect.Empty;
    private TimeSpan _lastFrameTime;
    private double _opacityTarget;

    public Viewfinder()
    {
        IsHitTestVisible = false;
        var brush = (Brush)Application.Current.FindResource("AccentBrush");
        _pen = new Pen(brush, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        _pen.Freeze();
        Effect = new DropShadowEffect
        {
            Color = (Color)Application.Current.FindResource("AccentColor"),
            BlurRadius = 18,
            ShadowDepth = 0,
            Opacity = 0.7,
        };
        Opacity = 0;
    }

    /// <summary>Ohne Nachführen: der Sucher sitzt sofort (Vorschaubilder, „Bewegung reduzieren“).</summary>
    public bool Instant { get; set; }

    /// <summary>Beobachtet den Tastaturfokus innerhalb der Bühne.</summary>
    public void Attach(FrameworkElement stage)
    {
        _stage = stage;
        stage.AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) => Follow(e.NewFocus)), handledEventsToo: true);
        CompositionTarget.Rendering += OnRendering;
    }

    public void Follow(IInputElement? element)
    {
        _target = element is FrameworkElement fe && GetIsTarget(fe) ? fe : null;
        _opacityTarget = _target is null ? 0 : 1;
        if (_target is not null && (Instant || _frame.IsEmpty)) _frame = TargetRect() ?? Rect.Empty;
        if (Instant)
        {
            Opacity = _opacityTarget;
            InvalidateVisual();
        }
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        double dt = _lastFrameTime == TimeSpan.Zero ? 0.016 : Math.Clamp((now - _lastFrameTime).TotalSeconds, 0, 0.1);
        _lastFrameTime = now;
        double blend = Instant ? 1 : 1 - Math.Exp(-dt / FollowSeconds);

        if (Math.Abs(Opacity - _opacityTarget) > 0.01) Opacity += (_opacityTarget - Opacity) * blend;
        else Opacity = _opacityTarget;

        if (_target is null || TargetRect() is not { } goal) return;
        var next = _frame.IsEmpty ? goal : Lerp(_frame, goal, blend);
        if (next == _frame) return;
        _frame = next;
        InvalidateVisual();
    }

    private Rect? TargetRect()
    {
        if (_target is null || _stage is null || !_target.IsVisible || !_stage.IsAncestorOf(_target)) return null;
        var bounds = _target.TransformToAncestor(_stage).TransformBounds(new Rect(_target.RenderSize));
        bounds.Inflate(Outset, Outset);
        return bounds;
    }

    private static Rect Lerp(Rect from, Rect to, double t)
    {
        static double L(double a, double b, double t) => Math.Abs(b - a) < 0.25 ? b : a + (b - a) * t;
        return new Rect(L(from.X, to.X, t), L(from.Y, to.Y, t), Math.Max(0, L(from.Width, to.Width, t)), Math.Max(0, L(from.Height, to.Height, t)));
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_frame.IsEmpty) return;
        double l = Math.Min(BracketLength, Math.Min(_frame.Width, _frame.Height) / 3);
        DrawCorner(dc, _frame.TopLeft, l, 1, 1);
        DrawCorner(dc, _frame.TopRight, l, -1, 1);
        DrawCorner(dc, _frame.BottomLeft, l, 1, -1);
        DrawCorner(dc, _frame.BottomRight, l, -1, -1);
    }

    private void DrawCorner(DrawingContext dc, Point corner, double length, int dx, int dy)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(corner.X, corner.Y + dy * length), isFilled: false, isClosed: false);
            ctx.LineTo(corner, isStroked: true, isSmoothJoin: true);
            ctx.LineTo(new Point(corner.X + dx * length, corner.Y), isStroked: true, isSmoothJoin: true);
        }
        geometry.Freeze();
        dc.DrawGeometry(null, _pen, geometry);
    }
}
