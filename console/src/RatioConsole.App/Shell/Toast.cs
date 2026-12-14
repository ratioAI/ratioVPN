using System.Windows;
using System.Windows.Controls;
using RatioConsole.App.Theme;

namespace RatioConsole.App.Shell;

/// <summary>Kurze Meldung oben rechts; verschwindet von selbst.</summary>
internal static class Toast
{
    public static Border Create(string text, string? glyph, ToastKind kind)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = new TextBlock { Text = glyph ?? DefaultGlyph(kind), FontSize = 24, Margin = new Thickness(0, 0, 14, 0) };
        icon.SetResourceReference(FrameworkElement.StyleProperty, "Text.Icon");
        icon.FontSize = 24;
        icon.SetResourceReference(TextBlock.ForegroundProperty, kind switch
        {
            ToastKind.Success => "MintBrush",
            ToastKind.Warning => "AmberBrush",
            ToastKind.Error => "CoralBrush",
            _ => "AccentBrush",
        });
        content.Children.Add(icon);
        var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 560, TextWrapping = TextWrapping.Wrap };
        label.SetResourceReference(FrameworkElement.StyleProperty, "Text.Label");
        content.Children.Add(label);

        var toast = new Border
        {
            Child = content,
            Padding = new Thickness(22, 16, 26, 16),
            CornerRadius = new CornerRadius(22),
            Margin = new Thickness(0, 0, 0, 12),
            BorderThickness = new Thickness(1),
        };
        toast.SetResourceReference(Border.BackgroundProperty, "SurfaceHighBrush");
        toast.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        return toast;
    }

    private static string DefaultGlyph(ToastKind kind) => kind switch
    {
        ToastKind.Success => Icons.Check,
        ToastKind.Warning or ToastKind.Error => Icons.Warning,
        _ => Icons.Info,
    };
}
