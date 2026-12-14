using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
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
            ShowActivated = true,
        };
        Composition.Attach(Context, Window);
    }

    public ConsoleContext Context { get; }
    public MainWindow Window { get; }

    public void Show()
    {
        Window.Show();
        // Nur ein aktives Fenster bekommt den Tastaturfokus; ohne ihn wechseln etwa die Einstellungen ihren Bereich nicht.
        Window.Activate();
        // Zweimal: Reihen bauen sich nach dem ersten Layout noch einmal auf und setzen dabei den Fokus.
        Pump();
        Pump();
        // Das Aktivieren kann den Fokus aufs Fenster legen; die Seite setzt ihn deshalb noch einmal, damit jeder Druck zählt.
        Context.Navigator.CurrentPage?.OnShown();
        Pump();
    }

    /// <summary>Simuliert Tastendrücke, als kämen sie vom Controller.</summary>
    public void Press(params UiAction[] actions)
    {
        foreach (var action in actions)
        {
            Context.Input.Dispatch(action);
            Pump();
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

    /// <summary>Zweites Fenster der Szene (Overlay); Save legt seine Bühne über die des Hauptfensters.</summary>
    public Window? TopWindow { get; set; }

    /// <summary>
    /// Zeichnet die Bühnen über VisualBrushes in voller Entwurfsgröße. Direkt gerendert kämen sie in der Größe heraus,
    /// auf die die Viewbox sie verkleinert hat, und der Bildschirm des CI-Rechners ist kleiner als 1920×1080.
    /// </summary>
    public void Save(string path)
    {
        Pump();
        var bitmap = new RenderTargetBitmap((int)MainWindow.StageWidth, (int)MainWindow.StageHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(DrawStage(Window.Stage));
        if (TopWindow is { } top && StageOf(top) is { } topStage)
        {
            if (top.Content is Panel { Background: { } dim }) bitmap.Render(Fill(dim));
            bitmap.Render(DrawStage(topStage));
        }
        WritePng(bitmap, path);
    }

    public void SaveWindow(Window window, string path)
    {
        TopWindow = window;
        Save(path);
    }

    /// <summary>Die Bühne eines Fensters ist das Kind seiner Viewbox.</summary>
    private static FrameworkElement? StageOf(Window window) =>
        FindViewbox((DependencyObject)window.Content)?.Child as FrameworkElement;

    private static Viewbox? FindViewbox(DependencyObject root)
    {
        if (root is Viewbox viewbox) return viewbox;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            if (FindViewbox(VisualTreeHelper.GetChild(root, i)) is { } found) return found;
        }
        return null;
    }

    /// <summary>Abdunklung eines Overlay-Fensters; sie liegt außerhalb seiner Bühne über dem ganzen Bildschirm.</summary>
    private static DrawingVisual Fill(Brush brush)
    {
        var visual = new DrawingVisual();
        using var drawing = visual.RenderOpen();
        drawing.DrawRectangle(brush, null, new Rect(0, 0, MainWindow.StageWidth, MainWindow.StageHeight));
        return visual;
    }

    /// <summary>Niedrigere Bühnen (Tastatur) liegen unten, wie am Bildschirm.</summary>
    private static DrawingVisual DrawStage(FrameworkElement stage)
    {
        stage.UpdateLayout();
        double width = stage.ActualWidth, height = stage.ActualHeight;
        var target = new Rect(0, MainWindow.StageHeight - height, width, height);
        var visual = new DrawingVisual();
        using var drawing = visual.RenderOpen();
        var brush = new VisualBrush(stage)
        {
            Stretch = Stretch.None,
            AlignmentX = AlignmentX.Left,
            AlignmentY = AlignmentY.Top,
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, width, height),
        };
        drawing.DrawRectangle(brush, null, target);
        return visual;
    }

    private static void WritePng(BitmapSource bitmap, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }
}
