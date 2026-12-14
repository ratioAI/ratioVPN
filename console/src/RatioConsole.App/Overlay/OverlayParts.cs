using System;
using System.Windows;
using System.Windows.Controls;

namespace RatioConsole.App.Overlay;

/// <summary>Knöpfe und Beschriftungen der Overlay-Leiste in den Stilen des Designsystems.</summary>
internal static class OverlayParts
{
    public const double ButtonGap = 12;
    public const double RoundButtonSize = 72;
    /// <summary>Innenabstand halb breiter Pillen, damit „Screenshot“ neben dem Symbol Platz hat.</summary>
    public const double CompactPadding = 20;
    private const double IconSize = 24;
    private const double IconTextGap = 16;

    /// <summary>Pillenknopf mit Symbol und Text; das Symbol übernimmt die Textfarbe, damit es beim Fokus mit umfärbt.</summary>
    public static Button Pill(string glyph, string text, Action onClick, string style = "PillButton") =>
        Pill(glyph, new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center }, onClick, style);

    public static Button Pill(string glyph, TextBlock label, Action onClick, string style = "PillButton")
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(InlineIcon(glyph, IconSize));
        label.Margin = new Thickness(IconTextGap, 0, 0, 0);
        content.Children.Add(label);
        return StyledButton(content, onClick, style);
    }

    /// <summary>Runder Knopf nur mit Symbol (Musiksteuerung).</summary>
    public static Button Round(UIElement content, Action onClick)
    {
        var button = StyledButton(content, onClick, "PillButton");
        button.Width = RoundButtonSize;
        button.Padding = new Thickness(0);
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        return button;
    }

    public static Button StyledButton(object content, Action onClick, string style)
    {
        var button = new Button { Content = content };
        button.SetResourceReference(FrameworkElement.StyleProperty, style);
        button.Click += (_, _) => onClick();
        return button;
    }

    /// <summary>Symbol ohne eigenen Stil, damit es die Vordergrundfarbe des Knopfs erbt.</summary>
    public static TextBlock InlineIcon(string glyph, double size)
    {
        var icon = new TextBlock { Text = glyph, FontSize = size, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        return icon;
    }

    /// <summary>Symbol in gedämpfter Farbe für Zeilen, die nur etwas anzeigen.</summary>
    public static TextBlock DimIcon(string glyph, double size)
    {
        var icon = new TextBlock { Text = glyph };
        icon.SetResourceReference(FrameworkElement.StyleProperty, "Text.Icon");
        icon.FontSize = size;
        icon.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        return icon;
    }

    public static TextBlock Text(string text, string style)
    {
        var block = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
        block.SetResourceReference(FrameworkElement.StyleProperty, style);
        return block;
    }
}
