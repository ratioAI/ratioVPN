using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RatioConsole.App.Services;
using RatioConsole.App.Services.Demo;
using RatioConsole.App.Shell;
using RatioConsole.Core.Diagnostics;
using RatioConsole.Core.Input;
using RatioConsole.Core.Settings;

namespace RatioConsole.Preview;

/// <summary>Baut die Konsole mit Demo-Diensten in einem unsichtbaren Fenster und speichert Bilder davon.</summary>
internal sealed class PreviewHarness
{
    /// <summary>Obergrenze für Hintergrundarbeit einer Szene (Ordner lesen); sonst hinge die CI.</summary>
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(20);

    public PreviewHarness(string tempRoot)
    {
        var paths = new AppPaths(tempRoot);
        paths.EnsureCreated();
        var store = new JsonFileStore<ConsoleSettings>(paths.SettingsFile);
        Context = Composition.Create(paths, new ConsoleSettings(), store, new FileLog(Path.Combine(paths.LogsDirectory, "vorschau.log")),
            new DemoPads(), demo: true, reduceMotion: true);
        Window = new MainWindow(Context, windowed: true)
        {
            Width = MainWindow.StageWidth,
            Height = MainWindow.StageHeight,
            WindowStyle = WindowStyle.None,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -30000,
            Top = -30000,
            ShowInTaskbar = false,
            ShowActivated = false,
        };
        Composition.Attach(Context, Window);
    }

    public ConsoleContext Context { get; }
    public MainWindow Window { get; }

    public void Show()
    {
        Window.Show();
        Pump();
    }

    /// <summary>Simuliert Tastendrücke, als kämen sie vom Controller.</summary>
    public void Press(params UiAction[] actions)
    {
        foreach (var action in actions)
        {
            Context.Input.Dispatch(action);
            Pump();
        }
    }

    /// <summary>Lässt den UI-Thread laufen, bis eine Aufgabe fertig ist, die im Hintergrund liest und dann die Oberfläche füllt.</summary>
    public static void WaitFor(Task task)
    {
        var deadline = DateTime.UtcNow + WaitTimeout;
        while (!task.IsCompleted)
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Die Szene wartet zu lange auf Hintergrundarbeit.");
            Pump();
        }
        task.GetAwaiter().GetResult();
        Pump();
    }

    /// <summary>Lässt Layout, Bindungen und Rendern laufen (ohne Application.Run).</summary>
    public static void Pump()
    {
        for (int i = 0; i < 6; i++)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
        }
    }

    public void Save(string path) => SaveStage(Window.Stage, path);

    /// <summary>
    /// Zeichnet eine Bühne über einen VisualBrush in voller Entwurfsgröße. Direkt gerendert käme sie in der Größe
    /// heraus, auf die die Viewbox sie verkleinert hat, und der Bildschirm des CI-Rechners ist kleiner als 1920×1080.
    /// </summary>
    public static void SaveStage(FrameworkElement stage, string path)
    {
        Pump();
        stage.UpdateLayout();
        var area = new Rect(0, 0, MainWindow.StageWidth, MainWindow.StageHeight);
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            var brush = new VisualBrush(stage)
            {
                Stretch = Stretch.None,
                AlignmentX = AlignmentX.Left,
                AlignmentY = AlignmentY.Top,
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = area,
            };
            drawing.DrawRectangle(brush, null, area);
        }
        var bitmap = new RenderTargetBitmap((int)area.Width, (int)area.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }
}
