using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using RatioConsole.App.Controls;
using RatioConsole.App.Services;
using RatioConsole.App.Shell;

namespace RatioConsole.App.Pages;

/// <summary>Ein/Aus vom Startbildschirm (Taste + oder System-Reihe): Bildschirm aus, Neustart, Herunterfahren, Desktop-Modus.</summary>
public sealed class PowerSheet : ConsoleSheet
{
    private readonly SystemActions _actions;
    private readonly Dictionary<PowerChoice, Tile> _tiles = [];
    private readonly PowerChoice _initialFocus;

    public PowerSheet(ConsoleContext context, SystemActions actions, PowerChoice initialFocus = PowerChoice.ScreenOff) : base(context)
    {
        _actions = actions;
        _initialFocus = initialFocus;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var choice in PowerChoices.All)
        {
            var tile = PowerChoices.CreateTile(choice);
            tile.Margin = new Thickness(0, 0, PowerChoices.TileGap, 0);
            tile.Click += (_, _) => Choose(choice);
            _tiles[choice] = tile;
            row.Children.Add(tile);
        }
        var body = new StackPanel();
        body.Children.Add(SheetFrame.Title("Ein/Aus"));
        body.Children.Add(row);
        Content = SheetFrame.Wrap(body);
    }

    protected override FrameworkElement DefaultFocus() => _tiles[_initialFocus];

    private void Choose(PowerChoice choice)
    {
        var navigator = Context.Navigator;
        if (PowerChoices.Question(choice) is not { } question)
        {
            navigator.CloseSheet();
            _actions.Run(choice);
            return;
        }
        navigator.ShowSheet(new ConfirmSheet(Context, question,
            onYes: () =>
            {
                navigator.CloseSheet();
                _actions.Run(choice);
            },
            onNo: () => navigator.ShowSheet(new PowerSheet(Context, _actions, choice))));
    }
}
