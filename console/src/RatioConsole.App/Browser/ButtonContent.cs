using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace RatioConsole.App.Browser;

/// <summary>
/// Inhalt für PillButton und ListButton aus Symbol und Text. Beides übernimmt die Schriftfarbe des Knopfes, damit es
/// auf der Akzentfläche des Fokus dunkel wird; die Textstile setzen sonst eine feste Farbe.
/// </summary>
internal static class ButtonContent
{
    public const double IconGap = 12;

    public static TextBlock Glyph(string glyph, double size)
    {
        var icon = new TextBlock { Text = glyph };
        icon.SetResourceReference(FrameworkElement.StyleProperty, "Text.Icon");
        icon.FontSize = size;
        FollowButtonForeground(icon);
        return icon;
    }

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
            if (i > 0) children[i].Margin = new Thickness(IconGap, 0, 0, 0);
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
