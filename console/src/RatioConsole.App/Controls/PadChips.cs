using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using RatioConsole.App.Theme;
using RatioConsole.Core.Input;

namespace RatioConsole.App.Controls;

/// <summary>Je Controller ein Chip mit Spielernummer und Akkustand; in der oberen Leiste und im Overlay.</summary>
public sealed class PadChips : WrapPanel
{
    public const int LowBatteryPercent = 20;
    public const double Gap = 12;

    public PadChips()
    {
        Orientation = Orientation.Horizontal;
    }

    /// <summary>Abstand unter jedem Chip, falls die Chips umbrechen (Overlay); die obere Leiste braucht keinen.</summary>
    public double RowGap { get; init; }

    public void Show(IReadOnlyList<PadInfo> pads)
    {
        Children.Clear();
        foreach (var pad in pads) Children.Add(CreateChip(pad));
    }

    private Border CreateChip(PadInfo pad)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(Icon(Icons.Gamepad, 22));
        var number = new TextBlock { Text = pad.Player.ToString(), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        number.SetResourceReference(StyleProperty, "Text.Label");
        content.Children.Add(number);
        if (pad.BatteryPercent is { } percent)
        {
            var battery = Icon(Icons.Battery(percent, pad.IsCharging), 20);
            battery.Margin = new Thickness(10, 0, 0, 0);
            battery.SetResourceReference(TextBlock.ForegroundProperty, percent < LowBatteryPercent && !pad.IsCharging ? "AmberBrush" : "TextDimBrush");
            content.Children.Add(battery);
        }
        var chip = new Border { Child = content, Margin = new Thickness(0, 0, Gap, RowGap) };
        chip.SetResourceReference(StyleProperty, "Chip");
        return chip;
    }

    private static TextBlock Icon(string glyph, double size)
    {
        var icon = new TextBlock { Text = glyph };
        icon.SetResourceReference(StyleProperty, "Text.Icon");
        icon.FontSize = size;
        return icon;
    }
}
