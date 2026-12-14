using System;
using System.Collections.Generic;
using System.IO;
using RatioConsole.App.Pages;
using RatioConsole.App.Services;
using RatioConsole.App.Services.Demo;
using RatioConsole.Core.Input;

namespace RatioConsole.Preview;

/// <summary>Jede Szene bringt die Konsole in einen Zustand, der als Bild gespeichert wird. Module ergänzen ihre Szenen hier.</summary>
internal static class Scenes
{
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
            ["bibliothek"] = h =>
            {
                h.Show();
                OpenLibrary(h);
                h.Press(UiAction.Right, UiAction.Right);
            },
            ["bibliothek-leer"] = h =>
            {
                h.Context.Library = DemoLibrary.CreateEmpty();
                h.Show();
                OpenLibrary(h);
            },
            ["spiel-optionen"] = h =>
            {
                h.Show();
                h.Press(UiAction.Options);
            },
            ["dateiauswahl"] = h =>
            {
                CreateDemoFiles(LibraryModule.DemoFolder(h.Context.Paths));
                h.Show();
                h.Context.ShowAddGame!();
                PreviewHarness.WaitFor(((FilePickerPage)h.Context.Navigator.CurrentPage!).Listing);
            },
        };

    private static void OpenLibrary(PreviewHarness h)
    {
        h.Context.Navigator.Navigate(h.Context.CreateLibraryPage!());
        PreviewHarness.Pump();
    }

    /// <summary>Ein paar erfundene Ordner und Dateien; die Textdatei zeigt, dass nur passende Endungen erscheinen.</summary>
    private static void CreateDemoFiles(string folder)
    {
        foreach (var name in new[] { "Emulatoren", "Indie-Spiele", "Werkzeuge" })
            Directory.CreateDirectory(Path.Combine(folder, name));
        foreach (var name in new[] { "Nebelküste.exe", "Orbit Drift.lnk", "Kartenhaus.exe", "liesmich.txt" })
            File.WriteAllText(Path.Combine(folder, name), "");
    }
}
