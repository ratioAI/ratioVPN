using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace RatioConsole.App.Controls;

/// <summary>
/// Symbol und Text für Pillen- und Listenknöpfe. Beide übernehmen Schrift und Farbe des Knopfes, damit die
/// Akzentfüllung beim Fokus auch das Symbol umfärbt; die Textstile setzen sonst eine feste Farbe.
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

    /// <summary>Symbol im Stil Text.Icon, das der Schriftfarbe des Knopfes folgt.</summary>
    public static TextBlock Glyph(string glyph, double size)
    {
        var icon = new TextBlock { Text = glyph };
        icon.SetResourceReference(FrameworkElement.StyleProperty, "Text.Icon");
        icon.FontSize = size;
        FollowButtonForeground(icon);
        return icon;
    }

    /// <summary>Text in einem der Textstile, der der Schriftfarbe des Knopfes folgt.</summary>
    public static TextBlock Caption(string text, string style)
    {
        var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(FrameworkElement.StyleProperty, style);
        FollowButtonForeground(label);
        return label;
    }

    /// <summary>Nebeneinander mit festem Abstand zwischen den Teilen.</summary>
    public static StackPanel Row(params FrameworkElement[] children)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        for (int i = 0; i < children.Length; i++)
        {
            if (i > 0) children[i].Margin = new Thickness(GlyphGap, 0, 0, 0);
            row.Children.Add(children[i]);
        }
        return row;
    }

    public static Button Pill(object content, Action click, string style = "PillButton")
    {
        var button = new Button { Content = content };
        button.SetResourceReference(FrameworkElement.StyleProperty, style);
        button.Click += (_, _) => click();
        return button;
    }

    private static void FollowButtonForeground(TextBlock text) =>
        text.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(Control.Foreground))
        {
            RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Control), 1),
        });
}
