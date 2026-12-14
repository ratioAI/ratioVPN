using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using RatioConsole.App.Browser;
using RatioConsole.App.Controls;
using RatioConsole.App.Services;
using RatioConsole.App.Shell;
using RatioConsole.Core.Browser;
using RatioConsole.Core.Input;
using RatioConsole.Core.Vpn;

namespace RatioConsole.App.Pages;

/// <summary>
/// Browser über Ratio VPN. Oben die Leiste, darunter die Seite; ohne bestätigte Verbindung die Sperre. Die Seite bleibt
/// über <see cref="BrowserService"/> erhalten, damit Tabs das Verlassen überstehen. Der linke Stick bewegt den echten
/// Mauszeiger, das Steuerkreuz schickt Pfeiltasten; im TV-Modus gibt es keinen Zeiger.
/// </summary>
public sealed partial class BrowserPage : ConsolePage
{
    public const double SideMargin = 96;
    public const double ToolbarTop = 110;
    public const double ContentGap = 16;
    public const double HintBarRoom = 100;
    public const double ContentTop = ToolbarTop + BrowserToolbar.BarHeight + ContentGap;
    public const double ContentBottom = MainWindow.StageHeight - HintBarRoom;
    public const double KeyboardTop = ContentBottom - OnScreenKeyboard.DesignHeight;
    /// <summary>Ein Feld, das kurz nach einem Klick den Fokus bekommt, öffnet die Tastatur; Autofokus beim Laden nicht.</summary>
    private static readonly TimeSpan AutoKeyboardWindow = TimeSpan.FromSeconds(2);
    /// <summary>Im TV-Modus ist B die Zurück-Taste der Seite; zweimal schnell verlässt den Browser.</summary>
    private static readonly TimeSpan TvLeaveWindow = TimeSpan.FromSeconds(1);

    private enum KeyboardPurpose
    {
        None,
        Address,
        PageField,
    }

    private enum BrowserView
    {
        Lock,
        Start,
        Web,
    }

    private readonly TabList _tabs = new();
    private readonly BrowserVpnLink _vpn;
    private readonly BrowserToolbar _toolbar = new();
    private readonly BrowserStartView _startView = new();
    private readonly LockView _lockView = new();
    private readonly PageSurface _surface = new() { Focusable = true, FocusVisualStyle = null };
    private readonly Grid _content = new();
    private readonly OnScreenKeyboard _keyboard = new();
    private readonly StackPanel _keyboardDock = new() { VerticalAlignment = VerticalAlignment.Bottom };
    private readonly WebViewDeck? _deck;
    private readonly CursorDriver? _cursor;
    private readonly HashSet<UiAction> _heldDirections = [];
    private KeyboardPurpose _keyboardPurpose;
    private BrowserView _view;
    private bool _isShown;
    private bool _isFieldFocused;
    private bool _isPasswordField;
    private DateTimeOffset _lastPageInputAt;
    private DateTimeOffset _lastTvBackAt;
    private IReadOnlyList<Hint> _hints = [];

    public BrowserPage(ConsoleContext context) : base(context)
    {
        _vpn = new BrowserVpnLink(context);
        BuildLayout();
        WireControls();
        if (!context.IsDemo)
        {
            _deck = new WebViewDeck(context);
            _cursor = new CursorDriver(context.Pads, ScreenBounds, CanMoveCursor);
            WireDeck(_deck);
            _deck.SetProxy(_vpn.State.ProxyPort, _vpn.Country);
        }
        HookTextTarget();
        _startView.ShowTiles(context.Settings.Browser.QuickTiles);
        context.Navigator.NativeLayer.SizeChanged += (_, _) => Refresh();
        Refresh();
    }

    public override IReadOnlyList<Hint> Hints => _hints;

    private static DateTimeOffset Now => DateTimeOffset.UtcNow;

    /// <summary>
    /// Ohne Adresse die Startansicht; eine Adresse kommt in den aktiven Tab, wenn er leer ist, sonst in einen neuen.
    /// Eine TV-Oberfläche, die schon offen ist, kommt nach vorn und läuft dort weiter.
    /// </summary>
    public void Open(string? url, BrowserMode mode)
    {
        string? address = url is null ? null : AddressParser.ToUrl(url, Context.Settings.Browser.SearchEngine);
        if (address is null) ShowBlankTab();
        else if (mode == BrowserMode.Tv && _tabs.FindTv(address) is { } openTv) _tabs.Select(openTv.Id);
        else if (_tabs.Active.IsBlank) LoadIntoBlankTab(address, mode == BrowserMode.Tv);
        else OpenInNewTab(address, mode == BrowserMode.Tv);
        ActiveTabChanged();
    }

    public override bool HandleAction(UiAction action)
    {
        if (_keyboardPurpose != KeyboardPurpose.None) return _keyboard.HandleAction(action);
        if (HandleTabAction(action)) return true;
        return _view switch
        {
            BrowserView.Web when _tabs.Active.IsTv => HandleTvAction(action),
            BrowserView.Web => HandleWebAction(action),
            _ => base.HandleAction(action),
        };
    }

    public override void OnShown()
    {
        _isShown = true;
        _startView.ShowTiles(Context.Settings.Browser.QuickTiles);
        Refresh();
        if (_keyboardPurpose == KeyboardPurpose.Address) _toolbar.AddressButton.Focus();
        else if (_view == BrowserView.Web) FocusView();
        else base.OnShown();
    }

    /// <summary>Ein Blatt oder eine andere Seite kommt darüber: das WebView würde sie als eigenes Fenster verdecken.</summary>
    public override void OnHidden()
    {
        base.OnHidden();
        _isShown = false;
        _heldDirections.Clear();
        Refresh();
    }

    protected override FrameworkElement? DefaultFocus() => _view switch
    {
        BrowserView.Lock => _lockView.ReconnectButton,
        BrowserView.Start => _startView.SearchButton,
        _ => null,
    };

    private void BuildLayout()
    {
        var root = new Grid();
        _toolbar.Margin = new Thickness(SideMargin, ToolbarTop, SideMargin, 0);
        _toolbar.VerticalAlignment = VerticalAlignment.Top;
        root.Children.Add(_toolbar);
        _content.Children.Add(_surface);
        _content.Children.Add(_startView);
        _content.Children.Add(_lockView);
        root.Children.Add(_content);
        var hintRoom = new Border { Height = HintBarRoom };
        hintRoom.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        _keyboardDock.Children.Add(_keyboard);
        _keyboardDock.Children.Add(hintRoom);
        root.Children.Add(_keyboardDock);
        Content = root;
    }

    private void WireControls()
    {
        _vpn.StateChanged += OnGateChanged;
        _toolbar.BackRequested += () => GoBack();
        _toolbar.ForwardRequested += () => GoForward();
        _toolbar.ReloadRequested += () => _deck?.Reload(_tabs.Active.Id);
        _toolbar.AddressRequested += OpenAddressEntry;
        _toolbar.TabsRequested += ShowTabList;
        _startView.SearchRequested += OpenAddressEntry;
        _startView.QuickTileRequested += url => Open(url, BrowserMode.Normal);
        _lockView.ReconnectRequested += () => _ = ReconnectAsync();
        _lockView.CountryRequested += SelectNextCountry;
        _keyboard.Submitted += OnKeyboardSubmitted;
        _keyboard.Closed += CloseKeyboard;
        Context.Pads.ButtonChanged += OnPadButton;
    }

    private void WireDeck(WebViewDeck deck)
    {
        deck.PageChanged += (tabId, url, title) =>
        {
            _tabs.Update(tabId, url, title.Length > 0 ? title : TabList.TitleFor(url));
            Refresh();
        };
        deck.HistoryChanged += _ => Refresh();
        deck.EnvironmentChanged += Refresh;
        deck.TextFocusChanged += OnTextFocus;
        deck.NavigationStarting += tabId =>
        {
            if (tabId == _tabs.Active.Id) LeaveField();
        };
        deck.NewTabRequested += (tabId, url) =>
        {
            // Seiten im Hintergrund oder hinter Home dürfen den aktiven Tab nicht wegnehmen.
            if (!_isShown || tabId != _tabs.Active.Id) return;
            OpenInNewTab(url, isTv: false);
            ActiveTabChanged();
        };
    }

    /// <summary>Wechselt der Proxy, baut das Deck die Umgebung neu auf; gesperrt ist kein Textfeld der Seite erreichbar.</summary>
    private void OnGateChanged()
    {
        _deck?.SetProxy(_vpn.State.ProxyPort, _vpn.Country);
        if (!_vpn.State.IsOpen) LeaveField();
        Refresh();
    }

    private void Refresh()
    {
        var gate = _vpn.State;
        var tab = _tabs.Active;
        var view = !gate.IsOpen ? BrowserView.Lock : tab.IsBlank ? BrowserView.Start : BrowserView.Web;
        bool isViewChanged = view != _view;
        _view = view;
        _toolbar.ShowTab(tab, _deck?.CanGoBack(tab.Id) == true, _deck?.CanGoForward(tab.Id) == true, _tabs.Tabs.Count);
        _toolbar.ShowVpn(gate, _vpn.Country, _vpn.PublicIp);
        ShowStageContent(view, gate);
        ShowWebContent(view, tab);
        UpdateHints();
        if (isViewChanged && _isShown && _keyboardPurpose == KeyboardPurpose.None) FocusView();
    }

    private void ShowStageContent(BrowserView view, GateState gate)
    {
        _lockView.Visibility = VisibleIf(view == BrowserView.Lock);
        if (view == BrowserView.Lock) _lockView.Show(gate.Reason, _vpn.Country);
        _startView.Visibility = VisibleIf(view == BrowserView.Start);
        bool isKeyboardOpen = _keyboardPurpose != KeyboardPurpose.None;
        double bottom = isKeyboardOpen ? KeyboardTop - ContentGap : ContentBottom;
        _content.Margin = new Thickness(SideMargin, ContentTop, SideMargin, MainWindow.StageHeight - bottom);
        _keyboardDock.Visibility = VisibleIf(isKeyboardOpen);
    }

    /// <summary>
    /// Das WebView nur, solange die Seite oben liegt. Der Platzhalter liegt immer darunter: er füllt die Fläche, solange
    /// ein Blatt darüber liegt oder das WebView noch lädt, und wird sonst vom WebView verdeckt.
    /// </summary>
    private void ShowWebContent(BrowserView view, BrowserTab tab)
    {
        bool isWeb = view == BrowserView.Web;
        bool isNative = isWeb && _isShown && _deck is not null;
        _surface.Visibility = VisibleIf(isWeb);
        if (isWeb) _surface.Show(tab);
        if (isNative) _deck!.Show(tab, NativeBounds());
        else _deck?.Hide();
        UpdateCursor(isNative && !tab.IsTv && _keyboardPurpose == KeyboardPurpose.None);
    }

    private void UpdateCursor(bool isWanted)
    {
        if (_cursor is null) return;
        if (!isWanted)
        {
            _cursor.Stop();
            return;
        }
        var area = NativeBounds();
        var center = Context.Navigator.NativeLayer.PointToScreen(new Point(area.X + area.Width / 2, area.Y + area.Height / 2));
        _cursor.Start(center, LayerScale());
    }

    private void FocusView()
    {
        switch (_view)
        {
            case BrowserView.Lock:
                _lockView.ReconnectButton.Focus();
                break;
            case BrowserView.Start:
                _startView.SearchButton.Focus();
                break;
            default:
                // Ohne fertiges WebView nimmt der Platzhalter den Fokus, sonst bliebe der Sucher an einem Knopf stehen.
                if (_deck?.Focus(_tabs.Active.Id) != true) _surface.Focus();
                break;
        }
    }

    private void UpdateHints()
    {
        var hints = BuildHints();
        if (hints.SequenceEqual(_hints)) return;
        _hints = hints;
        RaiseHintsChanged();
    }

    private IReadOnlyList<Hint> BuildHints()
    {
        if (_keyboardPurpose != KeyboardPurpose.None) return _keyboard.Hints;
        var back = new Hint(UiAction.Back, "Zurück");
        var address = new Hint(UiAction.Search, "Adresse");
        var tabs = new Hint(UiAction.Menu, "Tabs");
        var newTab = new Hint(UiAction.Info, "Neu");
        return _view switch
        {
            BrowserView.Lock => [new(UiAction.Confirm, "OK"), address, tabs, back],
            BrowserView.Start => [new(UiAction.Confirm, "Öffnen"), address, tabs, newTab, back],
            _ when _tabs.Active.IsTv => [new(UiAction.Confirm, "OK"), address, tabs, back],
            _ => [new(UiAction.Confirm, "Klick"), new(UiAction.Options, "Tastatur"), address, tabs, newTab, back],
        };
    }

    /// <summary>
    /// Inhaltsbereich in Pixeln der nativen Ebene. Gerechnet wird wie die Viewbox mit der Größe der Ebene selbst, weil
    /// die Fenstergröße im Fenstermodus den Rahmen mitzählt.
    /// </summary>
    private Rect NativeBounds()
    {
        var layer = Context.Navigator.NativeLayer;
        double scale = LayerScale();
        double left = (layer.ActualWidth - MainWindow.StageWidth * scale) / 2;
        double top = (layer.ActualHeight - MainWindow.StageHeight * scale) / 2;
        var margin = _content.Margin;
        return new Rect(
            left + margin.Left * scale,
            top + margin.Top * scale,
            Math.Max(0, (MainWindow.StageWidth - margin.Left - margin.Right) * scale),
            Math.Max(0, (MainWindow.StageHeight - margin.Top - margin.Bottom) * scale));
    }

    private double LayerScale()
    {
        var layer = Context.Navigator.NativeLayer;
        return Math.Min(layer.ActualWidth / MainWindow.StageWidth, layer.ActualHeight / MainWindow.StageHeight);
    }

    /// <summary>Fensterfläche in Bildschirmpixeln; der Zeiger verlässt sie nicht.</summary>
    private Rect ScreenBounds()
    {
        var layer = Context.Navigator.NativeLayer;
        return new Rect(layer.PointToScreen(new Point(0, 0)), layer.PointToScreen(new Point(layer.ActualWidth, layer.ActualHeight)));
    }

    /// <summary>Overlay und Tastatur über Spielen bekommen die Sticks nicht mit dem Zeiger geteilt.</summary>
    private bool CanMoveCursor() => Window.GetWindow(this) is { IsActive: true } && Context.Input.TopModal is null;

    private static Visibility VisibleIf(bool isVisible) => isVisible ? Visibility.Visible : Visibility.Collapsed;
}
