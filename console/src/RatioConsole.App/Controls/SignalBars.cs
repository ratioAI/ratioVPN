using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;

namespace RatioConsole.App.Controls;

/// <summary>Empfangsstärke als vier Balken steigender Höhe; leuchtende Balken in Textfarbe, die übrigen als Linie.</summary>
public sealed class SignalBars : StackPanel
{
    public const int Count = 4;
    private const double BarWidth = 6;
    private const double BarGap = 3;
    private const double StepHeight = 6;
    private const double BarRadius = 1.5;

    public SignalBars(int lit)
    {
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
        for (int i = 0; i < Count; i++)
        {
            var bar = new Rectangle
            {
                Width = BarWidth,
                Height = StepHeight * (i + 1),
                RadiusX = BarRadius,
                RadiusY = BarRadius,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, i < Count - 1 ? BarGap : 0, 0),
            };
            bar.SetResourceReference(Shape.FillProperty, i < lit ? "TextDimBrush" : "LineBrush");
            Children.Add(bar);
        }
    }
}
