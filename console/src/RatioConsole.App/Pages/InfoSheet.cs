using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using RatioConsole.App.Controls;
using RatioConsole.App.Services;
using RatioConsole.App.Shell;
using RatioConsole.Core.Input;

namespace RatioConsole.App.Pages;

/// <summary>Erklärung hinter einem ⓘ: Titel und ein kurzer Text. B, A oder noch einmal − schließt.</summary>
public sealed class InfoSheet : ConsoleSheet
{
    public const double TextWidth = 1100;

    public InfoSheet(ConsoleContext context, string title, string text) : base(context)
    {
        var paragraph = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = TextWidth, HorizontalAlignment = HorizontalAlignment.Left };
        paragraph.SetResourceReference(StyleProperty, "Text.Body");
        paragraph.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        var body = new StackPanel();
        body.Children.Add(SheetFrame.Title(title));
        body.Children.Add(paragraph);
        Content = SheetFrame.Wrap(body);
    }

    public override IReadOnlyList<Hint> Hints { get; } = [new(UiAction.Back, "Schließen")];

    public override bool HandleAction(UiAction action)
    {
        if (action is not (UiAction.Confirm or UiAction.Info)) return base.HandleAction(action);
        Context.Navigator.CloseSheet();
        return true;
    }
}
