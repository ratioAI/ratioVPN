using System;
using System.Windows;
using System.Windows.Controls;
using RatioConsole.App.Services;
using RatioConsole.App.Shell;
using RatioConsole.Core.Input;

namespace RatioConsole.App.Pages;

/// <summary>Rückfrage mit Ja und Nein. Der Fokus steht auf Nein, damit ein doppelter Druck auf A nichts auslöst.</summary>
public sealed class ConfirmSheet : ConsoleSheet
{
    public const double ButtonWidth = 240;
    public const double ButtonGap = 24;

    private readonly Action _onNo;
    private readonly Button _no;

    public ConfirmSheet(ConsoleContext context, string question, Action onYes, Action onNo) : base(context)
    {
        _onNo = onNo;
        var yes = CreateButton("Ja", onYes);
        yes.Margin = new Thickness(0, 0, ButtonGap, 0);
        _no = CreateButton("Nein", onNo);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(yes);
        buttons.Children.Add(_no);

        var body = new StackPanel();
        body.Children.Add(SheetFrame.Title(question));
        body.Children.Add(buttons);
        Content = SheetFrame.Wrap(body);
    }

    public override bool HandleAction(UiAction action)
    {
        if (action != UiAction.Back) return base.HandleAction(action);
        _onNo();
        return true;
    }

    protected override FrameworkElement DefaultFocus() => _no;

    /// <summary>Ja/Nein-Knopf in fester Breite; auch die Rückfrage nach einem neuen Bildschirmmodus nutzt ihn.</summary>
    internal static Button CreateButton(string text, Action onClick)
    {
        var button = new Button { Content = text, Width = ButtonWidth, HorizontalContentAlignment = HorizontalAlignment.Center };
        button.SetResourceReference(StyleProperty, "PillButton");
        button.Click += (_, _) => onClick();
        return button;
    }
}
