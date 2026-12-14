using System;
using System.IO;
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

    /// <summary>Zweites Fenster der Szene (Overlay, Tastatur); Save legt es über das Hauptfenster.</summary>
    public Window? TopWindow { get; set; }

    public void Save(string path)
    {
        if (TopWindow is { } top)
        {
            SaveWindow(top, path);
            return;
        }
        Pump();
        var bitmap = NewStageBitmap();
        bitmap.Render(LaidOutRoot(Window));
        WritePng(bitmap, path);
    }

    /// <summary>Hauptfenster und ein zweites Fenster darüber in einem Bild, so wie sie am Bildschirm übereinanderliegen.</summary>
    public void SaveWindow(Window window, string path)
    {
        Pump();
        var bitmap = NewStageBitmap();
        bitmap.Render(LaidOutRoot(Window));
        bitmap.Render(LaidOutRoot(window));
        WritePng(bitmap, path);
    }

    private static RenderTargetBitmap NewStageBitmap() =>
        new((int)MainWindow.StageWidth, (int)MainWindow.StageHeight, 96, 96, PixelFormats.Pbgra32);

    private static FrameworkElement LaidOutRoot(Window window)
    {
        var root = (FrameworkElement)window.Content;
        root.UpdateLayout();
        return root;
    }

    private static void WritePng(BitmapSource bitmap, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }
}
