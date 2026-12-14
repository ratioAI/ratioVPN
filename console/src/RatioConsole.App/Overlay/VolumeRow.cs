using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using RatioConsole.App.Services;
using RatioConsole.App.Theme;
using RatioConsole.Core.Audio;

namespace RatioConsole.App.Overlay;

/// <summary>
/// Lautstärke als ganze Zeile: Symbol, Balken mit 20 Segmenten und Prozentzahl. Links/rechts ändert die Lautstärke
/// (das übernimmt das Overlay), A schaltet stumm; der Fokus füllt die Zeile wie in Listen.
/// </summary>
internal sealed class VolumeRow : Button
{
    public const double IconSize = 26;
    /// <summary>Breite des Symbolfelds; fest, damit der Balken beim Stummschalten nicht springt.</summary>
    public const double IconBox = 32;
    /// <summary>Innenabstand des Stils ListButton; die Musikzeile richtet ihr Symbol daran aus.</summary>
    public const double IconInset = 24;
    public const double BarInset = 18;
    private const double SegmentWidth = 9;
    private const double SegmentHeight = 26;
    private const double SegmentGap = 4;
    private const double SegmentRadius = 2;
    private const double PercentWidth = 72;

    private readonly TextBlock _icon = OverlayParts.InlineIcon(Icons.Volume, IconSize);
    private readonly StackPanel _bar = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _percent = new() { Width = PercentWidth, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };

    public VolumeRow()
    {
        SetResourceReference(StyleProperty, "ListButton");
        for (int i = 0; i < VolumeSteps.Segments; i++)
        {
            _bar.Children.Add(new Rectangle
            {
                Width = SegmentWidth,
                Height = SegmentHeight,
                RadiusX = SegmentRadius,
                RadiusY = SegmentRadius,
                Margin = new Thickness(0, 0, i < VolumeSteps.Segments - 1 ? SegmentGap : 0, 0),
            });
        }
        _icon.Width = IconBox;
        _icon.TextAlignment = TextAlignment.Center;
        var content = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_icon, Dock.Left);
        content.Children.Add(_icon);
        DockPanel.SetDock(_percent, Dock.Right);
        content.Children.Add(_percent);
        _bar.Margin = new Thickness(BarInset, 0, 0, 0);
        content.Children.Add(_bar);
        Content = content;
    }

    /// <summary>null = kein Ausgabegerät; die Zeile bleibt bedienbar, zeigt aber nichts an.</summary>
    public void Show(VolumeState? state)
    {
        int? percent = state?.Percent;
        bool isMuted = state?.IsMuted ?? true;
        int lit = percent is { } value ? VolumeSteps.LitSegments(value) : 0;
        _icon.Text = isMuted ? Icons.Mute : Icons.Volume;
        _percent.Text = percent is null ? "–" : $"{percent} %";
        for (int i = 0; i < _bar.Children.Count; i++)
        {
            var segment = (Rectangle)_bar.Children[i];
            string brush = i >= lit ? "LineBrush" : isMuted ? "TextFaintBrush" : "TextBrush";
            segment.SetResourceReference(Shape.FillProperty, brush);
        }
    }
}
