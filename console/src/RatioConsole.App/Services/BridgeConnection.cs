using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RatioConsole.App.Windows;
using RatioConsole.Core.Settings;
using RatioConsole.Core.Vpn;

namespace RatioConsole.App.Services;

/// <summary>
/// Verbindung zu Ratio VPN über die Named Pipe „ratiovpn-control“: verbindet alle 2 s neu, solange Ratio VPN fehlt,
/// fragt danach jede Sekunde den Status ab und gibt Ereignisse sofort weiter. Changed und Signal kommen aus dem
/// Hintergrund; wer die Oberfläche ändert, wechselt selbst auf den UI-Thread.
/// </summary>
public sealed class BridgeConnection : IVpnBridge
{
    public const string PipeName = "ratiovpn-control";
    /// <summary>Kurz, weil ConnectAsync bei fehlender Pipe aktiv wartet; die Pause danach übernimmt ReconnectDelay.</summary>
    private const int ConnectTimeoutMs = 250;
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan StatusInterval = TimeSpan.FromSeconds(1);

    private readonly ConsoleContext _context;
    private readonly object _lock = new();
    private BridgeClient? _client;
    private BridgeStatus? _status;
    private DateTimeOffset? _statusRequestedAt;
    private DateTimeOffset? _downAt;
    private VpnSnapshot _current;
    private string _country;
    private string? _lastProblem;

    private BridgeConnection(ConsoleContext context)
    {
        _context = context;
        string country = context.Settings.Vpn.Country.ToUpperInvariant();
        _country = BridgeMessages.IsCountryCode(country) ? country : new VpnSettings().Country;
        _current = VpnSnapshot.Initial(_country);
    }

    public VpnSnapshot Current
    {
        get { lock (_lock) return _current; }
    }

    public IReadOnlyList<VpnConnection> Connections
    {
        get { lock (_lock) return _status?.Connections ?? []; }
    }

    public bool KillSwitch
    {
        get { lock (_lock) return _status?.KillSwitch ?? false; }
    }

    public event Action? Changed;
    public event Action<VpnSignal>? Signal;

    private static DateTimeOffset Now => DateTimeOffset.UtcNow;

    /// <summary>Legt die Verbindung an und startet die Schleife im Hintergrund.</summary>
    public static BridgeConnection Start(ConsoleContext context)
    {
        var bridge = new BridgeConnection(context);
        _ = Task.Run(bridge.RunAsync);
        return bridge;
    }

    public Task<ProxyLease> AssignAsync(string country, CancellationToken cancellationToken = default) =>
        RequireClient().AssignAsync(country, cancellationToken);

    public Task ReleaseAsync(int port, CancellationToken cancellationToken = default) =>
        RequireClient().ReleaseAsync(port, cancellationToken);

    public Task ConnectAsync(string country, CancellationToken cancellationToken = default) =>
        RequireClient().ConnectAsync(country, cancellationToken);

    public async Task SetKillSwitchAsync(bool on, CancellationToken cancellationToken = default)
    {
        bool killSwitch = await RequireClient().SetKillSwitchAsync(on, cancellationToken).ConfigureAwait(false);
        lock (_lock)
        {
            if (_status is not null) _status = _status with { KillSwitch = killSwitch };
        }
        Changed?.Invoke();
    }

    /// <summary>Muss auf dem UI-Thread laufen, weil ein Fehler beim Speichern als Meldung erscheint.</summary>
    public Task SelectCountryAsync(string country, CancellationToken cancellationToken = default)
    {
        if (!BridgeMessages.IsCountryCode(country)) throw new ArgumentException("Ländercode aus zwei Großbuchstaben erwartet", nameof(country));
        _context.Settings.Vpn.Country = country;
        _context.SaveSettings();
        VpnSignal? signal = null;
        lock (_lock)
        {
            _country = country;
            _downAt = null;
            bool hasLiveStatus = _status is not null && _current.State is not (VpnState.Disabled or VpnState.Unavailable);
            _current = hasLiveStatus ? _status!.SnapshotFor(country) : _current with { Country = country, PublicIp = null, TunnelName = null };
            if (hasLiveStatus && _statusRequestedAt is { } requestedAt) signal = VpnSignal.ForStatus(_current, requestedAt, _status!.Proxies);
        }
        Changed?.Invoke();
        if (signal is not null) Signal?.Invoke(signal);
        return Task.CompletedTask;
    }

    private BridgeClient RequireClient()
    {
        lock (_lock) return _client ?? throw new IOException("Ratio VPN läuft nicht");
    }

    private async Task RunAsync()
    {
        while (true)
        {
            var client = await TryConnectAsync().ConfigureAwait(false);
            if (client is not null)
            {
                await using (client.ConfigureAwait(false)) await RunSessionAsync(client).ConfigureAwait(false);
            }
            MarkLost();
            await Task.Delay(ReconnectDelay).ConfigureAwait(false);
        }
    }

    private async Task<BridgeClient?> TryConnectAsync()
    {
        var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            await pipe.ConnectAsync(ConnectTimeoutMs).ConfigureAwait(false);
            if (PipeOwner.IsTrusted(pipe, out string owner)) return new BridgeClient(pipe, OnEvent, _context.Log.Write);
            Report($"Pipe {PipeName} stammt nicht von Ratio VPN (Besitzer {owner}), ignoriert");
        }
        catch (TimeoutException)
        {
            Report("Ratio VPN läuft nicht");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Report($"Pipe {PipeName} nicht erreichbar: {ex.Message}");
        }
        pipe.Dispose();
        return null;
    }

    private async Task RunSessionAsync(BridgeClient client)
    {
        client.Start();
        BridgeHello hello;
        try
        {
            hello = await client.HelloAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or BridgeException)
        {
            Report($"Ratio VPN antwortet nicht: {ex.Message}");
            return;
        }
        _lastProblem = null;
        _context.Log.Write($"Verbunden mit Ratio VPN {hello.App} (Protokoll {hello.Version})");
        lock (_lock) _client = client;
        Signal?.Invoke(VpnSignal.Connected(Now));
        if (!hello.IsEnabled) MarkDisabled();

        bool isSubscribed = false;
        while (client.IsConnected)
        {
            isSubscribed = await PollAsync(client, isSubscribed).ConfigureAwait(false);
            await Task.WhenAny(client.Disconnected, Task.Delay(StatusInterval)).ConfigureAwait(false);
        }
    }

    /// <summary>Abonniert Ereignisse, sobald Ratio VPN es erlaubt, und fragt den Status ab.</summary>
    /// <returns>Ob die Ereignisse abonniert sind.</returns>
    private async Task<bool> PollAsync(BridgeClient client, bool isSubscribed)
    {
        try
        {
            if (!isSubscribed)
            {
                await client.SubscribeAsync().ConfigureAwait(false);
                isSubscribed = true;
            }
            var requestedAt = Now;
            ApplyStatus(await client.StatusAsync().ConfigureAwait(false), requestedAt);
        }
        catch (BridgeDisabledException)
        {
            MarkDisabled();
        }
        catch (BridgeException ex)
        {
            Report($"Ratio VPN meldet {ex.Error}");
        }
        catch (TimeoutException)
        {
            Report("Ratio VPN antwortet nicht");
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // Pipe weg: RunSessionAsync endet über IsConnected, die Sperre über MarkLost.
        }
        return isSubscribed;
    }

    private void ApplyStatus(BridgeStatus status, DateTimeOffset requestedAt)
    {
        VpnSnapshot snapshot;
        bool isChanged;
        lock (_lock)
        {
            // Eine Antwort, die vor einem „down“ angefragt wurde, würde die Verbindung fälschlich wieder als aktiv zeigen.
            if (_downAt is { } down && requestedAt <= down) return;
            snapshot = status.SnapshotFor(_country);
            isChanged = snapshot != _current || _status is null || status.KillSwitch != _status.KillSwitch
                || !status.Connections.SequenceEqual(_status.Connections);
            _status = status;
            _current = snapshot;
            if (_statusRequestedAt is null || requestedAt > _statusRequestedAt) _statusRequestedAt = requestedAt;
        }
        if (isChanged) Changed?.Invoke();
        Signal?.Invoke(VpnSignal.ForStatus(snapshot, requestedAt, status.Proxies));
    }

    /// <summary>Läuft auf dem Lese-Thread des Clients.</summary>
    private void OnEvent(BridgeEvent ev)
    {
        var now = Now;
        bool isChanged = false;
        lock (_lock)
        {
            bool isMine = string.Equals(ev.Country, _country, StringComparison.OrdinalIgnoreCase);
            switch (ev.Kind)
            {
                case BridgeEventKind.Down when isMine:
                    _downAt = now;
                    _current = _current with { State = VpnState.Down };
                    isChanged = true;
                    break;
                case BridgeEventKind.Ip when isMine && ev.PublicIp is not null:
                    _current = _current with { PublicIp = ev.PublicIp };
                    isChanged = true;
                    break;
                case BridgeEventKind.KillSwitch when ev.On is { } on && _status is not null:
                    _status = _status with { KillSwitch = on };
                    isChanged = true;
                    break;
            }
        }
        if (isChanged) Changed?.Invoke();
        Signal?.Invoke(VpnSignal.ForEvent(ev, now));
    }

    private void MarkDisabled()
    {
        bool isChanged;
        lock (_lock)
        {
            isChanged = _current.State != VpnState.Disabled;
            _status = null;
            _current = new VpnSnapshot(VpnState.Disabled, _country, Problem: BridgeErrors.Disabled);
        }
        if (isChanged)
        {
            _context.Log.Write("Ratio VPN: „Ratio Console erlauben“ ist aus");
            Changed?.Invoke();
        }
        Signal?.Invoke(VpnSignal.ForError(BridgeErrors.Disabled, Now));
    }

    /// <summary>Meldet den Verlust nur beim Übergang, nicht bei jedem vergeblichen Verbindungsversuch.</summary>
    private void MarkLost()
    {
        bool hadSession;
        lock (_lock)
        {
            if (_client is null && _current.State == VpnState.Unavailable) return;
            hadSession = _client is not null;
            _client = null;
            _status = null;
            _statusRequestedAt = null;
            _downAt = null;
            _current = new VpnSnapshot(VpnState.Unavailable, _country);
        }
        // Nach schnellem Neuverbinden stünde sonst nur „Verbunden“ im Protokoll, ohne Spur der kurzen Sperre.
        if (hadSession) _context.Log.Write("Verbindung zu Ratio VPN verloren");
        Changed?.Invoke();
        Signal?.Invoke(VpnSignal.Lost(Now));
    }

    /// <summary>Protokolliert ein Problem nur, wenn es sich vom letzten unterscheidet; sonst stünde es alle 2 s im Protokoll.</summary>
    private void Report(string problem)
    {
        if (problem == _lastProblem) return;
        _lastProblem = problem;
        _context.Log.Write(problem);
    }
}
