using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using RatioConsole.App.Services;
using RatioConsole.App.Shell;
using RatioConsole.App.Theme;
using RatioConsole.Core.Browser;
using RatioConsole.Core.Vpn;

namespace RatioConsole.App.Browser;

/// <summary>
/// Die WebView2-Steuerelemente der Tabs. Sie liegen außerhalb der skalierten Bühne, weil sich HWND-Inhalte nicht
/// skalieren lassen. Ohne Proxy gibt es keine Browser-Umgebung; wechselt der Proxy, werden alle Tabs geschlossen
/// und mit derselben Adresse neu geöffnet, sobald man sie wieder ansieht.
/// </summary>
internal sealed class WebViewDeck
{
    /// <summary>TV-Oberflächen wie youtube.com/tv erscheinen nur mit der Kennung eines Fernsehers.</summary>
    public const string TvUserAgent =
        "Mozilla/5.0 (SMART-TV; LINUX; Tizen 6.0) AppleWebKit/537.36 (KHTML, like Gecko) 76.0.3809.146/6.0 TV Safari/537.36";
    /// <summary>Aus drei Metern ist Text in normaler Größe zu klein; TV-Oberflächen sind schon dafür gebaut.</summary>
    public const double NormalZoom = 1.25;
    private static readonly TimeSpan BrowserExitTimeout = TimeSpan.FromSeconds(10);
    private static readonly System.Drawing.Color PageBackground = System.Drawing.Color.FromArgb(0x09, 0x0B, 0x10);

    private readonly ConsoleContext _context;
    private readonly Grid _host = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed };
    private readonly Dictionary<int, TabView> _views = [];
    private readonly NativeDialogGuard _dialogs;
    private CoreWebView2Environment? _environment;
    private bool _hasBrowserProcess;
    private (int? Port, string? Country) _wanted;
    private (int? Port, string? Country) _applied;
    private bool _isApplying;

    public WebViewDeck(ConsoleContext context)
    {
        _context = context;
        _dialogs = new NativeDialogGuard(context, IsVisible);
        context.Navigator.NativeLayer.Children.Add(_host);
    }

    /// <summary>Adresse oder Titel eines Tabs haben sich geändert (Tab-ID, Adresse, Titel).</summary>
    public event Action<int, string, string>? PageChanged;

    /// <summary>Zurück und Vor eines Tabs sind möglich geworden oder nicht mehr.</summary>
    public event Action<int>? HistoryChanged;

    public event Action<int, TextFocusMessage>? TextFocusChanged;

    /// <summary>Ein Tab lädt eine neue Seite; ein offenes Textfeld ist danach weg.</summary>
    public event Action<int>? NavigationStarting;

    /// <summary>Die Seite will nach einem Klick ein neues Fenster (Tab-ID, Adresse); es wird ein Tab.</summary>
    public event Action<int, string>? NewTabRequested;

    /// <summary>Die Umgebung ist neu aufgebaut oder weg; der sichtbare Tab muss neu gezeigt werden.</summary>
    public event Action? EnvironmentChanged;

    /// <summary>Ohne Port gibt es keine Umgebung, alle WebViews werden geschlossen.</summary>
    public void SetProxy(int? port, string country)
    {
        _wanted = (port, BridgeMessages.IsCountryCode(country) ? country : null);
        if (!_isApplying) _ = ApplyProxyAsync();
    }

    /// <summary>Zeigt den Tab in diesem Bereich (Pixel der nativen Ebene) und legt sein WebView bei Bedarf an.</summary>
    public void Show(BrowserTab tab, Rect bounds)
    {
        _host.Margin = new Thickness(bounds.X, bounds.Y, 0, 0);
        _host.Width = bounds.Width;
        _host.Height = bounds.Height;
        _host.Visibility = Visibility.Visible;
        foreach (var view in _views.Values) view.Control.Visibility = view.TabId == tab.Id ? Visibility.Visible : Visibility.Collapsed;
        if (!_views.ContainsKey(tab.Id) && tab.Url is not null) _ = CreateViewAsync(tab);
    }

    public void Hide()
    {
        _host.Visibility = Visibility.Collapsed;
    }

    /// <summary>Ist das WebView noch nicht bereit, lädt es die Adresse, sobald es fertig ist.</summary>
    public void Navigate(int tabId, string url)
    {
        if (!_views.TryGetValue(tabId, out var view)) return;
        if (CoreOf(tabId) is { } core) core.Navigate(url);
        else view.PendingUrl = url;
    }

    public void Close(int tabId)
    {
        if (!_views.Remove(tabId, out var view)) return;
        _host.Children.Remove(view.Control);
        view.Control.Dispose();
    }

    public bool CanGoBack(int tabId) => CoreOf(tabId)?.CanGoBack == true;

    public bool CanGoForward(int tabId) => CoreOf(tabId)?.CanGoForward == true;

    public void GoBack(int tabId)
    {
        if (CoreOf(tabId) is { CanGoBack: true } core) core.GoBack();
    }

    public void GoForward(int tabId)
    {
        if (CoreOf(tabId) is { CanGoForward: true } core) core.GoForward();
    }

    public void Reload(int tabId) => CoreOf(tabId)?.Reload();

    public DevToolsTextTarget? TextTargetFor(int tabId) => _views.TryGetValue(tabId, out var view) ? view.Input : null;

    /// <summary>Gibt dem WebView den Windows-Fokus zurück, z. B. nach dem Adressfeld.</summary>
    /// <returns>false, solange der Tab kein WebView hat.</returns>
    public bool Focus(int tabId) => _views.TryGetValue(tabId, out var view) && view.Control.Focus();

    private CoreWebView2? CoreOf(int tabId) => _views.TryGetValue(tabId, out var view) && view.Input is not null ? view.Control.CoreWebView2 : null;

    /// <summary>Arbeitet Wechsel der Reihe nach ab, auch wenn während des Abbaus schon der nächste kommt.</summary>
    private async Task ApplyProxyAsync()
    {
        _isApplying = true;
        try
        {
            while (_applied != _wanted)
            {
                var target = _wanted;
                await TearDownAsync();
                if (target.Port is { } port && target.Country is { } country) await CreateEnvironmentAsync(port, country);
                _applied = target;
            }
        }
        finally
        {
            _isApplying = false;
        }
        EnvironmentChanged?.Invoke();
    }

    /// <summary>
    /// Schließt alle WebViews und wartet, bis der Browserprozess weg ist. Erst dann darf eine Umgebung mit anderem
    /// Proxy denselben Profilordner nehmen; sonst hinge sie sich an den alten Prozess mit den alten Argumenten.
    /// </summary>
    private async Task TearDownAsync()
    {
        var environment = _environment;
        _environment = null;
        if (environment is null) return;
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        environment.BrowserProcessExited += (_, _) => exited.TrySetResult();
        foreach (int tabId in new List<int>(_views.Keys)) Close(tabId);
        if (!_hasBrowserProcess) return;
        _hasBrowserProcess = false;
        if (await Task.WhenAny(exited.Task, Task.Delay(BrowserExitTimeout)) != exited.Task)
            _context.Log.Write("Browser: alter Browserprozess endet nicht, neue Umgebung startet trotzdem");
    }

    private async Task CreateEnvironmentAsync(int port, string country)
    {
        string folder = Path.Combine(_context.Paths.WebViewDirectory, country);
        try
        {
            var options = new CoreWebView2EnvironmentOptions(ProxyArguments.ForPort(port));
            _environment = await CoreWebView2Environment.CreateAsync(null, folder, options);
            _context.Log.Write($"Browser: Umgebung für {country} über Proxy {port}");
        }
        catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or COMException or IOException or UnauthorizedAccessException)
        {
            _context.Log.Write($"Browser: Umgebung startet nicht: {ex.Message}");
            _context.Navigator.ShowToast("Browser startet nicht", Icons.Warning, ToastKind.Error);
        }
    }

    private async Task CreateViewAsync(BrowserTab tab)
    {
        if (_environment is not { } environment || tab.Url is not { } url) return;
        var control = new WebView2 { DefaultBackgroundColor = PageBackground, ZoomFactor = tab.IsTv ? 1 : NormalZoom };
        var view = new TabView(tab.Id, control) { PendingUrl = url };
        _views[tab.Id] = view;
        _host.Children.Add(control);
        // Schon vor dem Ende des Anlegens kann ein Browserprozess laufen, auf den der Abbau warten muss.
        _hasBrowserProcess = true;
        try
        {
            await control.EnsureCoreWebView2Async(environment);
            if (!_views.TryGetValue(tab.Id, out var current) || current != view) return;
            var core = control.CoreWebView2;
            Configure(core, tab);
            _dialogs.Attach(core, tab.Id);
            await core.AddScriptToExecuteOnDocumentCreatedAsync(PageScripts.FocusReporter);
            await core.AddScriptToExecuteOnDocumentCreatedAsync(PageScripts.FilePickerBlocker);
            view.Input = new DevToolsTextTarget(core, _context.Log);
            core.Navigate(view.PendingUrl);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException)
        {
            _context.Log.Write($"Browser: Tab startet nicht: {ex.Message}");
            // Nach einem Proxywechsel kann der Tab schon ein neues WebView haben; das bleibt.
            if (_views.TryGetValue(tab.Id, out var current) && current == view) Close(tab.Id);
        }
    }

    private void Configure(CoreWebView2 core, BrowserTab tab)
    {
        int tabId = tab.Id;
        core.Settings.AreDevToolsEnabled = false;
        if (tab.IsTv) core.Settings.UserAgent = TvUserAgent;
        core.SourceChanged += (_, _) => PageChanged?.Invoke(tabId, core.Source, core.DocumentTitle);
        core.DocumentTitleChanged += (_, _) => PageChanged?.Invoke(tabId, core.Source, core.DocumentTitle);
        core.HistoryChanged += (_, _) => HistoryChanged?.Invoke(tabId);
        core.NavigationStarting += (_, _) => NavigationStarting?.Invoke(tabId);
        core.WebMessageReceived += (_, e) => OnWebMessage(tabId, e.WebMessageAsJson);
        core.FrameCreated += (_, e) => e.Frame.WebMessageReceived += (_, message) => OnWebMessage(tabId, message.WebMessageAsJson);
        core.NewWindowRequested += (_, e) =>
        {
            // Ohne Handled öffnet WebView2 ein eigenes Fenster. Einen Popup-Blocker hat es nicht, deshalb zählen nur Klicks.
            e.Handled = true;
            if (e.IsUserInitiated && AddressParser.IsWebAddress(e.Uri)) NewTabRequested?.Invoke(tabId, e.Uri);
        };
        // Fremde Programme (mailto:, steam:// …) würden vor der Konsole aufgehen und ließen sich nicht bedienen.
        core.LaunchingExternalUriScheme += (_, e) => e.Cancel = true;
        core.PermissionRequested += (_, e) =>
        {
            if (e.PermissionKind == CoreWebView2PermissionKind.Geolocation) e.State = CoreWebView2PermissionState.Deny;
        };
        core.ProcessFailed += (_, e) => OnProcessFailed(tabId, e.ProcessFailedKind);
    }

    private void OnWebMessage(int tabId, string json)
    {
        if (PageScripts.ReadTextFocus(json) is { } message) TextFocusChanged?.Invoke(tabId, message);
        else if (PageScripts.IsFilePickerBlocked(json)) _dialogs.OnFilePickerBlocked(tabId);
    }

    /// <summary>Sieht man diesen Tab gerade? Dialoge anderer Tabs dürfen kein Blatt öffnen.</summary>
    private bool IsVisible(int tabId) =>
        _host.Visibility == Visibility.Visible && _views.TryGetValue(tabId, out var view) && view.Control.Visibility == Visibility.Visible;

    /// <summary>Eine abgestürzte Seite lädt neu; stirbt der Browserprozess, wird die ganze Umgebung neu aufgebaut.</summary>
    private void OnProcessFailed(int tabId, CoreWebView2ProcessFailedKind kind)
    {
        _context.Log.Write($"Browser: Prozess ausgefallen ({kind})");
        if (kind == CoreWebView2ProcessFailedKind.RenderProcessExited)
        {
            CoreOf(tabId)?.Reload();
            return;
        }
        if (kind != CoreWebView2ProcessFailedKind.BrowserProcessExited) return;
        _hasBrowserProcess = false;
        _applied = default;
        if (!_isApplying) _ = ApplyProxyAsync();
    }

    private sealed class TabView(int tabId, WebView2 control)
    {
        public int TabId { get; } = tabId;
        public WebView2 Control { get; } = control;
        /// <summary>Gesetzt, sobald das WebView bereit ist.</summary>
        public DevToolsTextTarget? Input { get; set; }
        /// <summary>Adresse, die geladen wird, sobald das WebView bereit ist.</summary>
        public required string PendingUrl { get; set; }
    }
}
