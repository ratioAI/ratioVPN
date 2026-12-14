using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using RatioConsole.App.Overlay;
using RatioConsole.App.Services.Demo;
using RatioConsole.Core.Input;

namespace RatioConsole.Preview;

/// <summary>Jede Szene bringt die Konsole in einen Zustand, der als Bild gespeichert wird. Module ergänzen ihre Szenen hier.</summary>
internal static class Scenes
{
    private static readonly TimeSpan RunningFor = TimeSpan.FromMinutes(83);

    public static readonly IReadOnlyDictionary<string, Action<PreviewHarness>> All =
        new Dictionary<string, Action<PreviewHarness>>(StringComparer.OrdinalIgnoreCase)
        {
            ["start"] = h => h.Show(),
            ["start-reihe"] = h =>
            {
                h.Show();
                h.Press(UiAction.Down, UiAction.Right, UiAction.Right, UiAction.Right, UiAction.Right, UiAction.Right);
            },
            ["start-web"] = h =>
            {
                h.Show();
                h.Press(UiAction.Down, UiAction.Down, UiAction.Down, UiAction.Right);
            },
            ["start-system"] = h =>
            {
                h.Show();
                h.Press(UiAction.Down, UiAction.Down, UiAction.Down, UiAction.Down);
            },
            ["overlay"] = h => OpenOverlayOverGame(h),
            ["overlay-beenden"] = h =>
            {
                OpenOverlayOverGame(h);
                h.Press(UiAction.Down, UiAction.Confirm);
            },
            ["overlay-ein-aus"] = h =>
            {
                OpenOverlayOverGame(h);
                h.Press(UiAction.Menu);
            },
            ["ein-aus"] = h =>
            {
                h.Show();
                h.Context.ShowPowerMenu();
                PreviewHarness.Pump();
            },
        };

    /// <summary>Overlay über dem Demo-Spiel „Nebelküste“, das seit 1:23 h läuft.</summary>
    private static void OpenOverlayOverGame(PreviewHarness h)
    {
        h.Show();
        var game = h.Context.Library.Games.First(g => g.Title == "Nebelküste");
        ((DemoLauncher)h.Context.Launcher).Simulate(game, DateTimeOffset.Now - RunningFor);
        h.Press(UiAction.Home);
        h.TopWindow = Application.Current.Windows.OfType<OverlayWindow>().Single();
    }
}
