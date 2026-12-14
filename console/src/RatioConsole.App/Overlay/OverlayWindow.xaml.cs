using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using RatioConsole.App.Controls;
using RatioConsole.App.Pages;
using RatioConsole.App.Services;
using RatioConsole.App.Shell;
using RatioConsole.App.Theme;
using RatioConsole.App.Windows;
using RatioConsole.Core.Audio;
using RatioConsole.Core.Input;
using RatioConsole.Core.Library;

namespace RatioConsole.App.Overlay;

/// <summary>
/// Overlay der Home-Taste. Links bleibt das Bild abgedunkelt sichtbar, rechts liegt die Leiste mit Spiel, Aktionen,
/// Lautstärke, Musik, VPN und Controllern. Ein/Aus und die Rückfrage dazu erscheinen in derselben Leiste.
/// </summary>
public partial class OverlayWindow : Window, IActionHandler
{
    public const double ButtonGap = OverlayParts.ButtonGap;
    public const double SectionGap = 28;
    private const double SubtitleGap = 6;
    private const double MediaIconSize = 24;
    /// <summary>Zwei Symbole teilen sich einen runden Knopf und sind deshalb kleiner.</summary>
    private const double PlayPauseIconSize = 20;
    private const string QuitText = "Spiel beenden";
    private const string QuitStreamingText = "Streaming beenden";
    private const string QuitConfirmText = "Wirklich beenden?";
    private const string HomeTitle = "Startbildschirm";
    private const string StreamingTitle = "Streaming";
    private static readonly TimeSpan QuitConfirmTime = TimeSpan.FromSeconds(4);

    private readonly ConsoleContext _context;
    private readonly HomeOverlay _owner;
    private readonly SystemActions _actions;
    private readonly DispatcherTimer _quitTimer = new() { Interval = QuitConfirmTime };
    private readonly TextBlock _gameTitle = OverlayParts.Text("", "Text.H1");
    private readonly TextBlock _gameTime = OverlayParts.Text("", "Text.Label");
    private readonly TextBlock _quitLabel = new() { Text = QuitText, VerticalAlignment = VerticalAlignment.Center };
    private readonly VolumeRow _volume = new();
    private readonly VpnLine _vpn = new();
    private readonly PadChips _pads = new() { RowGap = ButtonGap };
    private readonly TextBlock _question = OverlayParts.Text("", "Text.H1");
    private readonly Dictionary<PowerChoice, Tile> _powerTiles = [];
    private readonly Button _consoleButton;
    private readonly Button _quitButton;
    private readonly Button _confirmNo;
    private readonly FrameworkElement _mainView;
    private readonly FrameworkElement _powerView;
    private readonly FrameworkElement _confirmView;
    private FrameworkElement _currentView;
    private VolumeState? _lastVolume;
    private PowerChoice _pendingChoice;

    public OverlayWindow(ConsoleContext context, HomeOverlay owner, SystemActions actions)
    {
        InitializeComponent();
        _context = context;
        _owner = owner;
        _actions = actions;
        Finder.Instant = context.ReduceMotion;
        Finder.Attach(Stage);

        _consoleButton = OverlayParts.Pill(Icons.Home, "Zur Konsole", owner.ReturnToConsole);
        _quitButton = OverlayParts.Pill(Icons.Close, _quitLabel, OnQuitPressed, "DangerPillButton");
        _confirmNo = OverlayParts.StyledButton("Nein", BackToPowerChoices, "PillButton");
        _mainView = BuildMainView();
        _powerView = BuildPowerView();
        _confirmView = BuildConfirmView();
        _currentView = _mainView;
        ViewHost.Content = _mainView;

        _quitTimer.Tick += (_, _) => DisarmQuit();
        _volume.Click += (_, _) => ToggleMute();
        PreviewKeyDown += OnPreviewKeyDown;
        Stage.AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, _) => RefreshHints()), handledEventsToo: true);
        context.Launcher.RunningGameChanged += OnRunningGameChanged;
        context.Pads.PadsChanged += OnPadsChanged;
        context.Vpn.Changed += OnVpnChanged;
    }

    public IReadOnlyList<Hint> Hints
    {
        get
        {
            if (_currentView != _mainView) return [new(UiAction.Confirm, "OK"), new(UiAction.Back, "Zurück")];
            string confirm = !ReferenceEquals(Keyboard.FocusedElement, _volume) ? "OK"
                : _lastVolume?.IsMuted == true ? "Ton an"
                : "Stumm";
            return [new(UiAction.Confirm, confirm), new(UiAction.Back, "Schließen")];
        }
    }

    public event Action? HintsChanged;

    /// <summary>Frischt alles auf und zeigt die Hauptansicht; das Overlay ruft das vor jedem Öffnen.</summary>
    public void Prepare()
    {
        DisarmQuit();
        ShowGame();
        ShowVolume();
        _vpn.Show(_context.Vpn.Current);
        ShowPads();
        ShowView(_mainView);
    }

    public bool HandleAction(UiAction action)
    {
        switch (action)
        {
            case UiAction.Back:
                GoBack();
                return true;
            case UiAction.Menu when _currentView == _mainView:
                ShowView(_powerView);
                return true;
            case UiAction.Left or UiAction.Right when ReferenceEquals(Keyboard.FocusedElement, _volume):
                return StepVolume(action == UiAction.Right ? 1 : -1);
            case UiAction.Confirm:
                return UiInvoke.Activate(Keyboard.FocusedElement);
            default:
                return action.IsDirection() && FocusMover.Move(_currentView, action);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _quitTimer.Stop();
        _context.Launcher.RunningGameChanged -= OnRunningGameChanged;
        _context.Pads.PadsChanged -= OnPadsChanged;
        _context.Vpn.Changed -= OnVpnChanged;
        base.OnClosed(e);
    }

    private FrameworkElement BuildMainView()
    {
        var view = new StackPanel();
        _gameTime.Margin = new Thickness(0, SubtitleGap, 0, 0);
        _gameTime.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        view.Children.Add(_gameTitle);
        view.Children.Add(_gameTime);
        view.Children.Add(WithGap(_consoleButton, SectionGap));
        view.Children.Add(WithGap(_quitButton));
        view.Children.Add(WithGap(OverlayParts.Pill(Icons.Keyboard, "Tastatur", () => _owner.CloseThen(_context.Keyboard.ShowSystemKeyboard))));
        view.Children.Add(WithGap(BuildCaptureRow()));
        view.Children.Add(WithGap(_volume, SectionGap));
        view.Children.Add(WithGap(BuildMusicRow()));
        view.Children.Add(WithGap(_vpn, SectionGap));
        view.Children.Add(WithGap(_pads, SectionGap / 2));
        view.Children.Add(WithGap(OverlayParts.Pill(Icons.Power, "Ein/Aus", () => ShowView(_powerView)), SectionGap / 2));
        return view;
    }

    private Grid BuildCaptureRow()
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ButtonGap) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        var screenshot = OverlayParts.Pill(Icons.Camera, "Screenshot", () => _owner.CloseForCapture(_actions.TakeScreenshot));
        var clip = OverlayParts.Pill(Icons.Record, "Clip", () => _owner.CloseForCapture(_actions.SaveClip));
        screenshot.Padding = clip.Padding = new Thickness(OverlayParts.CompactPadding, 0, OverlayParts.CompactPadding, 0);
        Grid.SetColumn(clip, 2);
        row.Children.Add(screenshot);
        row.Children.Add(clip);
        return row;
    }

    /// <summary>Musik über die Medientasten von Windows, damit es mit jedem Player (Spotify, Edge, mpv) geht.</summary>
    private StackPanel BuildMusicRow()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = OverlayParts.DimIcon(Icons.Music, VolumeRow.IconSize);
        icon.Width = VolumeRow.IconBox;
        icon.Margin = new Thickness(VolumeRow.IconInset, 0, VolumeRow.BarInset, 0);
        row.Children.Add(icon);
        var playPause = new StackPanel { Orientation = Orientation.Horizontal };
        playPause.Children.Add(OverlayParts.InlineIcon(Icons.Play, PlayPauseIconSize));
        playPause.Children.Add(OverlayParts.InlineIcon(Icons.Pause, PlayPauseIconSize));
        row.Children.Add(OverlayParts.Round(OverlayParts.InlineIcon(Icons.Previous, MediaIconSize), _actions.PreviousTrack));
        row.Children.Add(WithGap(OverlayParts.Round(playPause, _actions.PlayPause), 0, ButtonGap));
        row.Children.Add(WithGap(OverlayParts.Round(OverlayParts.InlineIcon(Icons.Next, MediaIconSize), _actions.NextTrack), 0, ButtonGap));
        return row;
    }

    private FrameworkElement BuildPowerView()
    {
        var tiles = new UniformGrid { Columns = 2, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var choice in PowerChoices.All)
        {
            var tile = PowerChoices.CreateTile(choice);
            tile.Margin = new Thickness(0, 0, PowerChoices.TileGap, PowerChoices.TileGap);
            tile.Click += (_, _) => ChoosePower(choice);
            _powerTiles[choice] = tile;
            tiles.Children.Add(tile);
        }
        var view = new StackPanel();
        view.Children.Add(OverlayParts.Text("Ein/Aus", "Text.H1"));
        view.Children.Add(WithGap(tiles, SectionGap));
        return view;
    }

    private FrameworkElement BuildConfirmView()
    {
        var yes = OverlayParts.StyledButton("Ja", () => _owner.CloseThen(() => _actions.Run(_pendingChoice)), "PillButton");
        var view = new StackPanel();
        view.Children.Add(_question);
        view.Children.Add(WithGap(yes, SectionGap));
        view.Children.Add(WithGap(_confirmNo));
        return view;
    }

    private void ChoosePower(PowerChoice choice)
    {
        _pendingChoice = choice;
        if (PowerChoices.Question(choice) is not { } question)
        {
            _owner.CloseThen(() => _actions.Run(choice));
            return;
        }
        _question.Text = question;
        ShowView(_confirmView);
    }

    private void GoBack()
    {
        if (_currentView == _confirmView) BackToPowerChoices();
        else if (_currentView == _powerView) ShowView(_mainView);
        else _owner.Close();
    }

    private void BackToPowerChoices() => ShowView(_powerView, _powerTiles[_pendingChoice]);

    private void ShowView(FrameworkElement view, FrameworkElement? focus = null)
    {
        _currentView = view;
        ViewHost.Content = view;
        var target = focus ?? DefaultFocus(view);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (!target.Focus()) FocusMover.FocusFirst(view);
            RefreshHints();
        }));
    }

    private FrameworkElement DefaultFocus(FrameworkElement view) =>
        view == _powerView ? _powerTiles[PowerChoice.ScreenOff]
        : view == _confirmView ? _confirmNo
        : _consoleButton;

    private void OnQuitPressed()
    {
        if (!_quitTimer.IsEnabled)
        {
            _quitLabel.Text = QuitConfirmText;
            _quitTimer.Start();
            return;
        }
        DisarmQuit();
        if (_context.Launcher.RunningGame is not null) _owner.QuitGame();
        else _owner.QuitStreaming();
    }

    private void DisarmQuit()
    {
        _quitTimer.Stop();
        _quitLabel.Text = _context.Launcher.RunningGame is null ? QuitStreamingText : QuitText;
    }

    private void ShowGame()
    {
        var game = _context.Launcher.RunningGame;
        bool isStreaming = game is null && _context.StopStreaming is not null && _context.IsStreaming();
        _gameTitle.Text = game?.Title ?? (isStreaming ? StreamingTitle : HomeTitle);
        _gameTime.Text = _context.Launcher.RunningSince is { } since ? RunningTime.Describe(DateTimeOffset.Now - since) : "";
        _gameTime.Visibility = game is null ? Visibility.Collapsed : Visibility.Visible;
        _quitButton.Visibility = game is not null || isStreaming ? Visibility.Visible : Visibility.Collapsed;
        _quitLabel.Text = game is null ? QuitStreamingText : QuitText;
        if (_quitButton.Visibility != Visibility.Visible && ReferenceEquals(Keyboard.FocusedElement, _quitButton)) _consoleButton.Focus();
    }

    private void ShowPads()
    {
        _pads.Show(_context.Pads.Pads);
        _pads.Visibility = _context.Pads.Pads.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private bool StepVolume(int direction)
    {
        if (_context.Volume.Read() is not { } state) return false;
        _context.Volume.SetPercent(VolumeSteps.Next(state.Percent, direction));
        // Wer lauter oder leiser stellt, will etwas hören; wie bei den Lautstärketasten von Windows.
        if (state.IsMuted) _context.Volume.SetMuted(false);
        ShowVolume();
        return true;
    }

    private void ToggleMute()
    {
        if (_context.Volume.Read() is not { } state) return;
        _context.Volume.SetMuted(!state.IsMuted);
        ShowVolume();
    }

    private void ShowVolume()
    {
        _lastVolume = _context.Volume.Read();
        _volume.Show(_lastVolume);
        RefreshHints();
    }

    private void RefreshHints()
    {
        HintRow.Show(Hints, _context.Settings.Input.Layout, _context.Pads.PrimaryFamily);
        HintsChanged?.Invoke();
    }

    private void OnRunningGameChanged()
    {
        if (IsVisible) ShowGame();
    }

    private void OnPadsChanged()
    {
        if (IsVisible) ShowPads();
    }

    /// <summary>Ratio VPN meldet sich aus einem Hintergrund-Thread.</summary>
    private void OnVpnChanged() => Dispatcher.BeginInvoke(new Action(() =>
    {
        if (IsVisible) _vpn.Show(_context.Vpn.Current);
    }));

    /// <summary>Tastatur als Ersatz für den Controller, wie im Hauptfenster.</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        UiAction? action = e.Key switch
        {
            Key.Up => UiAction.Up,
            Key.Down => UiAction.Down,
            Key.Left => UiAction.Left,
            Key.Right => UiAction.Right,
            Key.Enter or Key.Space => UiAction.Confirm,
            Key.Escape or Key.Back or Key.BrowserBack => UiAction.Back,
            Key.F10 => UiAction.Menu,
            Key.F11 or Key.BrowserHome => UiAction.Home,
            _ => null,
        };
        if (action is null) return;
        e.Handled = true;
        if (InputSender.IsOwnInput()) return;
        _context.Input.Dispatch(action.Value);
    }

    private static T WithGap<T>(T element, double top = ButtonGap, double left = 0) where T : FrameworkElement
    {
        element.Margin = new Thickness(left, top, 0, 0);
        return element;
    }
}
