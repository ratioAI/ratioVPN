using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace RatioConsole.App.Browser;

/// <summary>
/// Ring um den echten Mauszeiger, damit man ihn aus drei Metern findet. Das Fenster liegt ganz oben, lässt jeden Klick
/// durch und wird nie aktiv; es bewegt sich in Bildschirmpixeln, damit es genau mit dem Zeiger mitläuft.
/// </summary>
internal sealed class CursorHaloWindow : Window
{
    public const double RingSize = 44;
    public const double RingThickness = 3;
    public const double GlowRadius = 16;

    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TRANSPARENT = 0x00000020L;
    private const long WS_EX_TOOLWINDOW = 0x00000080L;
    private const long WS_EX_LAYERED = 0x00080000L;
    private const long WS_EX_NOACTIVATE = 0x08000000L;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOACTIVATE = 0x0010;

    private readonly ScaleTransform _scale = new(1, 1);
    private IntPtr _handle;
    private double _halfPixels;

    public CursorHaloWindow()
    {
        Title = "Ratio Console Zeiger";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        IsHitTestVisible = false;
        SizeToContent = SizeToContent.WidthAndHeight;

        var ring = new Ellipse
        {
            Width = RingSize,
            Height = RingSize,
            Stroke = Brushes.White,
            StrokeThickness = RingThickness,
            Margin = new Thickness(GlowRadius),
            Effect = new DropShadowEffect
            {
                Color = (Color)Application.Current.FindResource("AccentColor"),
                BlurRadius = GlowRadius,
                ShadowDepth = 0,
                Opacity = 0.9,
            },
        };
        Content = new Border { Child = ring, LayoutTransform = _scale };
        SourceInitialized += (_, _) => MakeClickThrough();
    }

    /// <summary>Zeigt den Ring in der Größe der Bühne (44 Entwurfspixel bei 1080p).</summary>
    public void ShowScaled(double stageScale)
    {
        _scale.ScaleX = _scale.ScaleY = stageScale;
        if (!IsVisible) Show();
        UpdateLayout();
        double dpi = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1;
        _halfPixels = ActualWidth * dpi / 2;
    }

    /// <summary>Mittelpunkt in Bildschirmpixeln.</summary>
    public void MoveTo(int x, int y)
    {
        if (_handle == IntPtr.Zero) return;
        int half = (int)Math.Round(_halfPixels);
        SetWindowPos(_handle, HWND_TOPMOST, x - half, y - half, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
    }

    private void MakeClickThrough()
    {
        _handle = new WindowInteropHelper(this).Handle;
        long style = GetWindowLongPtr(_handle, GWL_EXSTYLE).ToInt64();
        SetWindowLongPtr(_handle, GWL_EXSTYLE, new IntPtr(style | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);
}
