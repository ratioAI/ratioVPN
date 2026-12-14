using System.Windows;
using System.Windows.Controls;

namespace RatioConsole.App.Controls;

/// <summary>Seiten legen ihre Teile in Entwurfspixeln auf eine Canvas; das hält jede Platzierung in einer Zeile.</summary>
public static class CanvasLayout
{
    public static void Place(this Canvas canvas, UIElement element, double left, double top)
    {
        Canvas.SetLeft(element, left);
        Canvas.SetTop(element, top);
        canvas.Children.Add(element);
    }
}
