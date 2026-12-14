using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using RatioConsole.App.Controls;
using RatioConsole.App.Services;
using RatioConsole.App.Shell;
using RatioConsole.App.Windows;

namespace RatioConsole.App.Overlay;

/// <summary>
/// Bildschirmtastatur über Spielen und Launchern: ein Fenster ganz oben am unteren Bildschirmrand, das nie
/// aktiviert wird. So bleibt das Spiel im Vordergrund und bekommt die Eingaben über SendInput.
/// </summary>
public sealed class KeyboardWindow : Window, IKeyboardService
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_NOACTIVATE = 0x08000000L;
    private const long WS_EX_TOOLWINDOW = 0x00000080L;

    private readonly ConsoleContext _context;
    private readonly OnScreenKeyboard _keyboard = new() { Width = MainWindow.StageWidth };
    /// <summary>Zählt jedes Öffnen mit, damit eine späte Antwort zum Passwortfeld nicht die nächste Eingabe trifft.</summary>
    private int _openCount;

    public KeyboardWindow(ConsoleContext context)
    {
        _context = context;
        Title = "Ratio Console Tastatur";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        Content = new Viewbox { Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Bottom, Child = _keyboard };

        _keyboard.Closed += HideSystemKeyboard;
        _keyboard.Submitted += HideSystemKeyboard;
        SourceInitialized += (_, _) => PreventActivation();
        context.Launcher.RunningGameChanged += OnRunningGameChanged;
    }

    public bool IsSystemKeyboardOpen => IsVisible;

    /// <summary>Das Ziel wird beim Öffnen bestimmt, damit Text dort landet, wo gerade getippt werden soll.</summary>
    public void ShowSystemKeyboard()
    {
        if (IsVisible) return;
        _keyboard.Target = _context.ActiveTextTarget();
        _keyboard.InitialText = "";
        _keyboard.IsPassword = false;
        _keyboard.ShowHintColumn(_context.Settings.Input.Layout, _context.Pads.PrimaryFamily);
        PlaceAtBottom();
        Show();
        _context.Input.PushModal(_keyboard);
        _ = MaskPasswordFieldAsync(++_openCount);
    }

    public void HideSystemKeyboard()
    {
        _context.Input.RemoveModal(_keyboard);
        _keyboard.Target = null;
        Hide();
    }

    /// <summary>Anmeldungen in Launchern laufen über diese Tastatur; ihr Passwort soll nicht groß auf dem Beamer stehen.</summary>
    private async Task MaskPasswordFieldAsync(int openCount)
    {
        bool isPassword = await Task.Run(() => FocusedField.IsPassword(_context.Log));
        if (isPassword && IsVisible && openCount == _openCount) _keyboard.IsPassword = true;
    }

    /// <summary>Endet das Spiel, kommt die Konsole nach vorn; eine offene Tastatur finge dann deren Eingaben ab.</summary>
    private void OnRunningGameChanged()
    {
        if (IsVisible && _context.Launcher.RunningGame is null) HideSystemKeyboard();
    }

    /// <summary>Volle Breite, Höhe wie die Tastatur auf der skalierten Bühne.</summary>
    private void PlaceAtBottom()
    {
        double screenWidth = SystemParameters.PrimaryScreenWidth;
        double screenHeight = SystemParameters.PrimaryScreenHeight;
        double scale = Math.Min(screenWidth / MainWindow.StageWidth, screenHeight / MainWindow.StageHeight);
        Width = screenWidth;
        Height = OnScreenKeyboard.DesignHeight * scale;
        Left = 0;
        Top = screenHeight - Height;
    }

    private void PreventActivation()
    {
        var handle = new WindowInteropHelper(this).Handle;
        long style = GetWindowLongPtr(handle, GWL_EXSTYLE).ToInt64();
        SetWindowLongPtr(handle, GWL_EXSTYLE, new IntPtr(style | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW));
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
}
