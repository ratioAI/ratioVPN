using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using RatioConsole.App.Services;
using RatioConsole.App.Shell;
using RatioConsole.Core.Input;

namespace RatioConsole.App.Pages.Settings;

/// <summary>
/// „Behalten?“ nach einem neuen Bildschirmmodus. Ohne Antwort kommt nach 15 Sekunden der alte Modus zurück, denn zeigt
/// der Beamer nichts, sieht man auch diese Frage nicht. Der Fokus steht auf Nein, damit wildes Drücken nichts festschreibt.
/// </summary>
public sealed class DisplayKeepSheet : ConsoleSheet
{
    public const int Seconds = 15;
    private const double CountdownGap = 8;
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    private readonly Action _keep;
    private readonly Action _revert;
    private readonly DispatcherTimer _timer = new() { Interval = Tick };
    private readonly TextBlock _countdown = new();
    private readonly Button _no;
    private int _remaining = Seconds;
    private bool _isDecided;

    public DisplayKeepSheet(ConsoleContext context, Action keep, Action revert) : base(context)
    {
        _keep = keep;
        _revert = revert;
        var yes = ConfirmSheet.CreateButton("Ja", () => Decide(isKept: true));
        yes.Margin = new Thickness(0, 0, ConfirmSheet.ButtonGap, 0);
        _no = ConfirmSheet.CreateButton("Nein", () => Decide(isKept: false));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(yes);
        buttons.Children.Add(_no);

        var title = SheetFrame.Title("Behalten?");
        title.Margin = new Thickness(0);
        _countdown.SetResourceReference(StyleProperty, "Text.Body");
        _countdown.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        _countdown.Margin = new Thickness(0, CountdownGap, 0, SheetFrame.TitleGap);
        ShowRemaining();

        var body = new StackPanel();
        body.Children.Add(title);
        body.Children.Add(_countdown);
        body.Children.Add(buttons);
        Content = SheetFrame.Wrap(body);

        // Der Zähler läuft auch weiter, wenn das Blatt verdeckt oder geschlossen wird: zurück ist der sichere Ausgang.
        _timer.Tick += (_, _) => CountDown();
        _timer.Start();
    }

    public override bool HandleAction(UiAction action)
    {
        if (action != UiAction.Back) return base.HandleAction(action);
        Decide(isKept: false);
        return true;
    }

    protected override FrameworkElement DefaultFocus() => _no;

    private void CountDown()
    {
        _remaining--;
        if (_remaining <= 0) Decide(isKept: false);
        else ShowRemaining();
    }

    private void ShowRemaining() => _countdown.Text = $"Zurück in {_remaining} s";

    private void Decide(bool isKept)
    {
        if (_isDecided) return;
        _isDecided = true;
        _timer.Stop();
        if (ReferenceEquals(Context.Navigator.CurrentSheet, this)) Context.Navigator.CloseSheet();
        if (isKept) _keep();
        else _revert();
    }
}
