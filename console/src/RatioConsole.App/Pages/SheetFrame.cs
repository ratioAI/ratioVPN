using System.Windows;
using System.Windows.Controls;

namespace RatioConsole.App.Pages;

/// <summary>Fläche eines Blatts: unten angedockt, oben gerundet, unten Platz für die Tastenhinweise.</summary>
public static class SheetFrame
{
    public const double SideMargin = 96;
    public const double TopPadding = 48;
    /// <summary>Die Hinweisleiste liegt über dem Blatt und braucht die unteren 100 px.</summary>
    public const double BottomPadding = 124;
    public const double Radius = 22;
    public const double TitleGap = 32;

    public static Border Wrap(UIElement content)
    {
        var frame = new Border
        {
            Child = content,
            CornerRadius = new CornerRadius(Radius, Radius, 0, 0),
            Padding = new Thickness(SideMargin, TopPadding, SideMargin, BottomPadding),
        };
        frame.SetResourceReference(Border.BackgroundProperty, "SheetBrush");
        return frame;
    }

    public static TextBlock Title(string text)
    {
        var title = new TextBlock { Text = text, Margin = new Thickness(0, 0, 0, TitleGap) };
        title.SetResourceReference(FrameworkElement.StyleProperty, "Text.H1");
        return title;
    }
}
