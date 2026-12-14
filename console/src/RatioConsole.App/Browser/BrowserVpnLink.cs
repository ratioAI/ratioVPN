using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Threading;
using RatioConsole.App.Services;
using RatioConsole.Core.Vpn;

namespace RatioConsole.App.Browser;

/// <summary>
/// Verbindet die Browser-Sperre mit Ratio VPN: übersetzt Nachrichten der Pipe in Eingaben der <see cref="BrowserGate"/>,
/// holt den Proxy für das gewählte Land und gibt ihn beim Landeswechsel zurück. Alles läuft auf dem UI-Thread.
/// </summary>
internal sealed class BrowserVpnLink
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan LeaseRetryDelay = TimeSpan.FromSeconds(2);

    private readonly ConsoleContext _context;
    private readonly BrowserGate _gate;
    private ProxyLease? _lease;
    private bool _isAssigning;
    private DateTimeOffset _nextAssignAt = DateTimeOffset.MinValue;
    /// <summary>Zählt Verbindungen zur Pipe; ein Proxy aus einer alten Verbindung hat Ratio VPN schon wieder geschlossen.</summary>
    private int _session;
    private string? _lastLeaseProblem;

    public BrowserVpnLink(ConsoleContext context)
    {
        _context = context;
        var vpn = context.Vpn;
        _gate = new BrowserGate(vpn.Current.Country);
        StartFrom(vpn.Current);
        State = _gate.State;

        var dispatcher = Dispatcher.CurrentDispatcher;
        vpn.Signal += signal => dispatcher.BeginInvoke(() => Apply(signal));
        vpn.Changed += () => dispatcher.BeginInvoke(OnVpnChanged);
        // Die Demo meldet keinen laufenden Status; ohne Uhr bleibt ihr letzter Status gültig.
        if (!context.IsDemo)
        {
            var timer = new DispatcherTimer(TickInterval, DispatcherPriority.Normal, (_, _) => Tick(), dispatcher);
            timer.Start();
        }
        _ = RequestLeaseAsync();
    }

    public GateState State { get; private set; }

    public string Country => _gate.Country;

    /// <summary>Öffentliche IP des Landes; die Zuteilung kennt sie schon, bevor der nächste Status kommt.</summary>
    public string? PublicIp => _context.Vpn.Current.PublicIp ?? _lease?.PublicIp;

    /// <summary>Kommt auf dem UI-Thread.</summary>
    public event Action? StateChanged;

    private static DateTimeOffset Now => DateTimeOffset.UtcNow;

    /// <summary>Verbindet neu, falls das Land getrennt ist.</summary>
    public async Task ReconnectAsync()
    {
        await _context.Vpn.ConnectAsync(_gate.Country);
        _nextAssignAt = DateTimeOffset.MinValue;
        await RequestLeaseAsync();
    }

    /// <summary>Der Zustand beim Start; danach kommt alles über Signal.</summary>
    private void StartFrom(VpnSnapshot current)
    {
        switch (current.State)
        {
            case VpnState.Unknown or VpnState.Unavailable:
                return;
            case VpnState.Disabled:
                _gate.PipeConnected(Now);
                _gate.Error(BridgeErrors.Disabled);
                return;
            default:
                _gate.PipeConnected(Now);
                _gate.Status(current, Now);
                return;
        }
    }

    private void Apply(VpnSignal signal)
    {
        switch (signal.Kind)
        {
            case VpnSignalKind.PipeConnected:
                _session++;
                _gate.PipeConnected(signal.At);
                break;
            case VpnSignalKind.PipeLost:
                _session++;
                _lease = null;
                _gate.PipeLost(signal.At);
                break;
            case VpnSignalKind.Status when signal.Snapshot is { } snapshot:
                _gate.Status(snapshot, signal.At, signal.Proxies);
                if (_lease is { } lease && !_gate.HasLease) RenewClosedLease(lease);
                break;
            case VpnSignalKind.Event when signal.Event is { } ev && IsForSelectedCountry(ev):
                _gate.Event(ev.Kind, signal.At);
                break;
            case VpnSignalKind.Error when signal.Error is { } error:
                ApplyError(error);
                break;
        }
        Refresh();
    }

    private bool IsForSelectedCountry(BridgeEvent ev) => string.Equals(ev.Country, _gate.Country, StringComparison.OrdinalIgnoreCase);

    /// <summary>„disabled“ heißt auch: Ratio VPN hat alle Proxys geschlossen.</summary>
    private void ApplyError(string error)
    {
        if (error == BridgeErrors.Disabled) _lease = null;
        _gate.Error(error);
    }

    /// <summary>
    /// Ratio VPN hat den Proxy geschlossen, ohne dass die Pipe abriss, etwa weil „Ratio Console erlauben“ kurz aus war.
    /// Ohne neue Zuteilung bliebe der Browser an einem toten Port, den sich ein anderes Programm nehmen könnte.
    /// </summary>
    private void RenewClosedLease(ProxyLease lease)
    {
        _context.Log.Write($"Browser: Proxy {lease.Port} ist in Ratio VPN geschlossen, neuer wird angefordert");
        _lease = null;
        _nextAssignAt = DateTimeOffset.MinValue;
        _ = RequestLeaseAsync();
    }

    private void OnVpnChanged()
    {
        string country = _context.Vpn.Current.Country;
        if (string.Equals(country, _gate.Country, StringComparison.OrdinalIgnoreCase)) return;
        if (_lease is { } old) _ = ReleaseAsync(old.Port);
        _lease = null;
        _gate.SelectCountry(country);
        _nextAssignAt = DateTimeOffset.MinValue;
        Refresh();
        _ = RequestLeaseAsync();
    }

    private void Tick()
    {
        _gate.Tick(Now);
        Refresh();
        _ = RequestLeaseAsync();
    }

    private async Task RequestLeaseAsync()
    {
        if (_lease is not null || _isAssigning || Now < _nextAssignAt) return;
        _isAssigning = true;
        string country = _gate.Country;
        int session = _session;
        try
        {
            var lease = await _context.Vpn.AssignAsync(country);
            if (session != _session || country != _gate.Country)
            {
                _ = ReleaseAsync(lease.Port);
                return;
            }
            _lease = lease;
            _lastLeaseProblem = null;
            _gate.LeaseGranted(lease.Port, Now, hasServer: lease.TunnelName is not null);
        }
        catch (BridgeException ex) when (ex.Error is BridgeErrors.Disabled or BridgeErrors.NoServer)
        {
            ApplyError(ex.Error);
        }
        catch (Exception ex) when (ex is BridgeException or TimeoutException or IOException or ObjectDisposedException)
        {
            ReportLeaseProblem(ex.Message);
        }
        finally
        {
            _isAssigning = false;
            _nextAssignAt = Now + LeaseRetryDelay;
            Refresh();
        }
    }

    private async Task ReleaseAsync(int port)
    {
        try
        {
            await _context.Vpn.ReleaseAsync(port);
        }
        catch (Exception ex) when (ex is BridgeException or TimeoutException or IOException or ObjectDisposedException)
        {
            // Ohne Pipe hat Ratio VPN den Proxy schon selbst freigegeben; sonst schließt er spätestens mit der Sitzung.
            _context.Log.Write($"Browser: Proxy {port} nicht freigegeben: {ex.Message}");
        }
    }

    /// <summary>Ohne Ratio VPN schlägt jeder Versuch fehl; protokolliert wird nur ein neuer Grund.</summary>
    private void ReportLeaseProblem(string problem)
    {
        if (problem == _lastLeaseProblem) return;
        _lastLeaseProblem = problem;
        _context.Log.Write($"Browser: kein Proxy: {problem}");
    }

    private void Refresh()
    {
        var state = _gate.State;
        if (state == State) return;
        State = state;
        StateChanged?.Invoke();
    }
}
