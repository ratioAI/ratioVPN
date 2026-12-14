using System.Windows;
using System.Windows.Controls;

namespace RatioConsole.App.Controls;

/// <summary>
/// Symbol und Text für Pillen- und Listenknöpfe. Beide erben Schrift und Farbe vom Knopf, damit die Akzentfüllung
/// beim Fokus auch das Symbol umfärbt.
/// </summary>
public static class ButtonContent
{
    public const double GlyphSize = 24;
    public const double GlyphGap = 12;

    public static FrameworkElement Create(string glyph, string text)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(CreateGlyph(glyph, GlyphSize, new Thickness(0, 0, GlyphGap, 0)));
        panel.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        return panel;
    }

    public static TextBlock CreateGlyph(string glyph, double size, Thickness margin)
    {
        var icon = new TextBlock { Text = glyph, FontSize = size, Margin = margin, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        return icon;
    }
}
