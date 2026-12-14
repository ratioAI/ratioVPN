using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using RatioConsole.Core.Input;

namespace RatioConsole.App.Controls;

/// <summary>Tastenhinweis: was eine Taste auf der aktuellen Seite tut, ein Wort pro Taste.</summary>
public sealed record Hint(UiAction Action, string Text);

/// <summary>Untere Leiste mit den Tastenhinweisen der aktuellen Seite.</summary>
public sealed class HintBar : StackPanel
{
    public const double Spacing = 36;

    public HintBar()
    {
        Orientation = Orientation.Horizontal;
        HorizontalAlignment = HorizontalAlignment.Left;
    }

    public void Show(IReadOnlyList<Hint> hints, ButtonLayout layout, PadFamily family)
    {
        Children.Clear();
        foreach (var hint in hints)
        {
            var button = ButtonMap.ToButton(hint.Action, layout);
            if (button is null) continue;
            var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, Spacing, 0) };
            item.Children.Add(new ButtonGlyph { Label = ButtonMap.LabelFor(button.Value, family) });
            var text = new TextBlock { Text = hint.Text, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            text.SetResourceReference(StyleProperty, "Text.Label");
            text.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
            item.Children.Add(text);
            Children.Add(item);
        }
    }
}
