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
            ["einstellungen-ton"] = h => OpenSettings(h, SettingsArea.Sound),
            ["einstellungen-bild"] = h => OpenSettings(h, SettingsArea.Display),
            ["einstellungen-controller"] = h => OpenSettings(h, SettingsArea.Controller),
            ["einstellungen-netzwerk"] = h => OpenSettings(h, SettingsArea.Network),
            ["einstellungen-vpn"] = h => OpenSettings(h, SettingsArea.Vpn),
            ["einstellungen-bibliothek"] = h => OpenSettings(h, SettingsArea.Library),
            ["einstellungen-system"] = h => OpenSettings(h, SettingsArea.System),
            ["einstellungen-info"] = h =>
            {
                // Lippensynchron hat einen Infotext; − zeigt ihn als Blatt.
                OpenSettings(h, SettingsArea.Sound);
                h.Press(UiAction.Down, UiAction.Down, UiAction.Info);
            },
            ["einstellungen-behalten"] = h =>
            {
                // Kleinere Auflösung vormerken und anwenden: dann läuft die Rückfrage mit Countdown.
                OpenSettings(h, SettingsArea.Display);
                h.Press(UiAction.Left, UiAction.Confirm);
            },
            ["einstellungen-koppeln"] = h =>
            {
                // Unter A/B tauschen, Joy-Cons und den zwei Demo-Controllern steht „Neuen Controller koppeln“.
                OpenSettings(h, SettingsArea.Controller);
                h.Press(UiAction.Down, UiAction.Down, UiAction.Down, UiAction.Down, UiAction.Confirm);
            },
        };

    /// <summary>Reihenfolge der Bereiche in der linken Spalte der Einstellungen.</summary>
    private enum SettingsArea
    {
        Sound,
        Display,
        Controller,
        Network,
        Vpn,
        Library,
        System,
    }

    /// <summary>Einstellungen über dem Startbildschirm, Bereich gewählt und Fokus auf seiner ersten Zeile.</summary>
    private static void OpenSettings(PreviewHarness h, SettingsArea area)
    {
        h.Show();
        h.Context.Navigator.Navigate(h.Context.CreateSettingsPage());
        PreviewHarness.Pump();
        for (int i = 0; i < (int)area; i++) h.Press(UiAction.Down);
        h.Press(UiAction.Right);
    }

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
