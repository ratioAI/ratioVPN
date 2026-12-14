using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using RatioConsole.App;

namespace RatioConsole.Preview;

/// <summary>
/// Aufruf: RatioConsole.Preview.exe &lt;Ausgabeordner&gt; [Szene …]. Ohne Szenen werden alle gerendert, jede in
/// einem eigenen Prozess, weil sich ein Fenster ohne Application.Run nur einmal sauber zeichnen lässt.
/// </summary>
internal static class Program
{
    private const int ChildTimeoutMs = 60_000;
    private const string FailedScenesFile = "fehlgeschlagen.txt";
    private const int SceneFailedExitCode = 3;

    [STAThread]
    private static int Main(string[] args)
    {
        var outDir = Path.GetFullPath(args.FirstOrDefault() ?? "vorschau");
        Directory.CreateDirectory(outDir);
        var scenes = args.Skip(1).ToList();
        if (scenes.Count == 0) return RenderAllInChildProcesses(outDir);
        if (scenes.Count > 1)
        {
            Console.Error.WriteLine("Pro Prozess genau eine Szene.");
            return 2;
        }
        return RenderScene(outDir, scenes[0]);
    }

    /// <summary>
    /// Eine hängende Szene wird samt Unterprozessen beendet, sonst wartet der CI-Schritt endlos auf sie.
    /// Fehlgeschlagene Szenen stehen in fehlgeschlagen.txt, weil ein Fensterprogramm keine Konsolenausgabe hat.
    /// </summary>
    private static int RenderAllInChildProcesses(string outDir)
    {
        var failed = new List<string>();
        foreach (var name in Scenes.All.Keys)
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            start.ArgumentList.Add(outDir);
            start.ArgumentList.Add(name);
            using var child = Process.Start(start)!;
            if (!child.WaitForExit(ChildTimeoutMs))
            {
                child.Kill(entireProcessTree: true);
                failed.Add($"{name}: hängt");
            }
            else if (child.ExitCode != 0)
            {
                failed.Add($"{name}: Exitcode {child.ExitCode}");
            }
        }
        var report = Path.Combine(outDir, FailedScenesFile);
        if (failed.Count == 0)
        {
            File.Delete(report);
            return 0;
        }
        File.WriteAllLines(report, failed);
        return 1;
    }

    private static int RenderScene(string outDir, string name)
    {
        if (!Scenes.All.TryGetValue(name, out var scene))
        {
            Console.Error.WriteLine($"Unbekannte Szene: {name}");
            return 2;
        }
        var app = new App.App();
        app.InitializeComponent();
        var temp = Path.Combine(Path.GetTempPath(), "ratioconsole-vorschau-" + Guid.NewGuid().ToString("N"));
        try
        {
            var harness = new PreviewHarness(temp);
            scene(harness);
            var file = Path.Combine(outDir, name + ".png");
            harness.Save(file);
            Console.WriteLine(file);
            harness.Window.Hide();
            return 0;
        }
        catch (Exception ex)
        {
            // Ohne Konsole und ohne Fehlerdialog bliebe der Grund sonst unsichtbar; die CI gibt diese Datei aus.
            File.WriteAllText(Path.Combine(outDir, name + ".fehler.txt"), ex.ToString());
            return SceneFailedExitCode;
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
        }
    }
}
