using System.Windows;
using System.Windows.Controls;
using RatioConsole.App.Services;
using RatioConsole.App.Shell;

namespace RatioConsole.App.Pages;

/// <summary>Leere Seite mit Titel und Symbol, solange ein Bereich noch nicht eingebaut ist.</summary>
public sealed class PlaceholderPage : ConsolePage
{
    public PlaceholderPage(ConsoleContext context, string title, string glyph) : base(context)
    {
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var icon = new TextBlock { Text = glyph };
        icon.SetResourceReference(StyleProperty, "Text.Icon");
        icon.FontSize = 96;
        icon.SetResourceReference(TextBlock.ForegroundProperty, "TextFaintBrush");
        panel.Children.Add(icon);
        var heading = new TextBlock { Text = title, Margin = new Thickness(0, 24, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
        heading.SetResourceReference(StyleProperty, "Text.H1");
        panel.Children.Add(heading);
        Content = panel;
    }
}
