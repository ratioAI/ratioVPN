using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using RatioConsole.App.Shell;
using RatioConsole.App.Theme;
using RatioConsole.App.Windows;
using RatioConsole.Core.Streaming;
using RatioConsole.Core.Vpn;

namespace RatioConsole.App.Services;

/// <summary>
/// Startet Streaming-Kacheln: Edge im App-Modus mit eigenem Profil, mit VPN über einen Proxy von Ratio VPN, oder den
/// eingebauten Browser mit TV-Oberfläche. Endet Edge, gibt die Konsole den Proxy frei und holt sich den Vordergrund.
/// </summary>
public sealed class StreamingLauncher : IStreamingLauncher
{
    /// <summary>Endet der gestartete Prozess so schnell, hat er das Fenster an ein laufendes Edge mit demselben Profil übergeben.</summary>
    private static readonly TimeSpan HandOffWindow = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ProfilePollInterval = TimeSpan.FromSeconds(2);
    /// <summary>So lange darf Edge nach dem Schließen der Fenster noch aufräumen, bevor es beendet wird.</summary>
    private static readonly TimeSpan CloseGrace = TimeSpan.FromSeconds(5);

    private readonly ConsoleContext _context;
    private readonly MainWindow _window;
    private int _runningSessions;
    /// <summary>Zählt Verbindungen zur Pipe; die Proxys einer alten Verbindung hat Ratio VPN schon selbst geschlossen.</summary>
    private int _pipeGeneration;
    /// <summary>Pipe-Verbindung und Land des Proxys, mit dem das Edge mit VPN zuletzt gestartet wurde.</summary>
    private (int Generation, string Country)? _vpnEdge;
    private bool _isStarting;

    public StreamingLauncher(ConsoleContext context, MainWindow window)
    {
        _context = context;
        _window = window;
        context.Vpn.Signal += OnVpnSignal;
    }

    public bool IsStreaming => Volatile.Read(ref _runningSessions) > 0;

    public async Task LaunchAsync(StreamingTile tile)
    {
        if (tile.Launch == StreamingLaunch.BrowserTv)
        {
            _context.Browser.Open(tile.Url, BrowserMode.Tv);
            return;
        }
        // Ein zweites A während der Proxy-Anfrage würde Edge doppelt starten.
        if (_isStarting) return;
        _isStarting = true;
        try
        {
            if (await StartEdgeAsync(tile) is { } session) _ = WatchAsync(session);
        }
        finally
        {
            _isStarting = false;
        }
    }

    public async Task StopAsync()
    {
        string root = _context.Paths.EdgeProfileDirectory;
        var profiles = new[] { EdgeArguments.ProfileFor(root, useVpn: true), EdgeArguments.ProfileFor(root, useVpn: false) };
        await Task.Run(() => CloseEdge(profiles));
    }

    /// <summary>Erst höflich schließen, damit Edge die Wiedergabeposition speichert; hängt es, wird es beendet.</summary>
    private void CloseEdge(IReadOnlyList<string> profiles)
    {
        foreach (var profile in profiles)
        {
            var processes = EdgeProcesses.FindUsing(profile);
            try
            {
                foreach (var process in processes) process.CloseMainWindow();
                foreach (var process in processes)
                {
                    if (process.WaitForExit(CloseGrace)) continue;
                    _context.Log.Write($"Streaming: Edge {process.Id} reagiert nicht und wird beendet");
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                _context.Log.Write($"Streaming: Edge nicht beendet: {ex.Message}");
            }
            finally
            {
                foreach (var process in processes) process.Dispose();
            }
        }
    }

    private async Task<EdgeSession?> StartEdgeAsync(StreamingTile tile)
    {
        if (EdgeLocator.Find() is not { } edge)
        {
            _context.Navigator.ShowToast("Edge fehlt", Icons.Warning, ToastKind.Error);
            return null;
        }
        int generation = Volatile.Read(ref _pipeGeneration);
        ProxyLease? lease = null;
        if (tile.UseVpn)
        {
            lease = await AssignAsync();
            if (lease is null) return null;
            await CloseStaleVpnEdgeAsync(generation, lease.Country);
        }

        string profileRoot = _context.Paths.EdgeProfileDirectory;
        if (Start(edge, EdgeArguments.Build(tile.Url, profileRoot, lease?.Port)) is not { } process)
        {
            if (lease is not null) _ = ReleaseAsync(lease.Port, generation);
            _context.Navigator.ShowToast("Edge startet nicht", Icons.Warning, ToastKind.Error);
            return null;
        }
        if (lease is not null) _vpnEdge = (generation, lease.Country);
        Interlocked.Increment(ref _runningSessions);
        _context.Log.Write($"Streaming: {tile.Title} in Edge {(lease is null ? "ohne VPN" : $"über Proxy {lease.Port}")}");
        return new EdgeSession(tile.Title, process, lease, generation, EdgeArguments.ProfileFor(profileRoot, lease is not null), Environment.TickCount64);
    }

    /// <summary>
    /// Ein laufendes Edge übernimmt neue Fenster mit seinem alten Proxy. Stammt der aus einer früheren Verbindung zu
    /// Ratio VPN, ist er dort schon geschlossen; gilt er einem anderen Land, liefe das Fenster über das falsche Land.
    /// </summary>
    private async Task CloseStaleVpnEdgeAsync(int generation, string country)
    {
        if (_vpnEdge is not { } running || (running.Generation == generation && running.Country == country)) return;
        string profile = EdgeArguments.ProfileFor(_context.Paths.EdgeProfileDirectory, useVpn: true);
        if (!await IsProfileOpenAsync(profile)) return;
        _context.Log.Write("Streaming: Edge mit altem Proxy wird geschlossen");
        await Task.Run(() => CloseEdge([profile]));
    }

    private async Task<ProxyLease?> AssignAsync()
    {
        string country = _context.Vpn.Current.Country;
        try
        {
            return await _context.Vpn.AssignAsync(country);
        }
        catch (Exception ex) when (ex is BridgeException or TimeoutException or IOException or ObjectDisposedException or ArgumentException)
        {
            _context.Log.Write($"Streaming: kein Proxy für {country}: {ex.Message}");
            _context.Navigator.ShowToast($"Kein VPN für {country}", Icons.Shield, ToastKind.Warning);
            return null;
        }
    }

    private Process? Start(string edge, IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo(edge) { UseShellExecute = false };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        try
        {
            return Process.Start(start);
        }
        catch (Win32Exception ex)
        {
            _context.Log.Write($"Streaming: Edge startet nicht: {ex.Message}");
            return null;
        }
    }

    private async Task WatchAsync(EdgeSession session)
    {
        await session.Process.WaitForExitAsync();
        if (Environment.TickCount64 - session.StartedAtMs < HandOffWindow.TotalMilliseconds)
        {
            _context.Log.Write($"Streaming: {session.Title} läuft im schon offenen Edge");
            while (await IsProfileOpenAsync(session.ProfileDirectory)) await Task.Delay(ProfilePollInterval);
        }
        End(session);
    }

    private async Task<bool> IsProfileOpenAsync(string profileDirectory)
    {
        try
        {
            return await Task.Run(() => EdgeProcesses.AnyUsing(profileDirectory));
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            // Ohne Prozessliste lässt sich nicht weiter warten; lieber kommt die Konsole zu früh zurück als nie.
            _context.Log.Write($"Streaming: Edge-Prozesse nicht lesbar: {ex.Message}");
            return false;
        }
    }

    private void End(EdgeSession session)
    {
        session.Process.Dispose();
        if (session.Lease is { } lease) _ = ReleaseAsync(lease.Port, session.Generation);
        _context.Log.Write($"Streaming: {session.Title} beendet");
        bool isLastSession = Interlocked.Decrement(ref _runningSessions) == 0;
        // Ein Edge im Hintergrund, das endet, darf kein laufendes Spiel verdrängen.
        if (!isLastSession || _context.Launcher.RunningGame is not null) return;
        // Eine offene Tastatur über Edge finge sonst die Eingaben des Startbildschirms ab.
        if (_context.Keyboard.IsSystemKeyboardOpen) _context.Keyboard.HideSystemKeyboard();
        Foreground.BringToFront(_window);
    }

    private async Task ReleaseAsync(int port, int generation)
    {
        // Nach einer neuen Verbindung kann Ratio VPN denselben Port schon dem Browser gegeben haben.
        if (generation != Volatile.Read(ref _pipeGeneration))
        {
            _context.Log.Write($"Streaming: Proxy {port} endete schon mit der alten Verbindung zu Ratio VPN");
            return;
        }
        try
        {
            await _context.Vpn.ReleaseAsync(port);
        }
        catch (Exception ex) when (ex is BridgeException or TimeoutException or IOException or ObjectDisposedException)
        {
            _context.Log.Write($"Streaming: Proxy {port} nicht freigegeben: {ex.Message}");
        }
    }

    /// <summary>Kommt aus dem Lesethread der Pipe.</summary>
    private void OnVpnSignal(VpnSignal signal)
    {
        bool closesProxies = signal.Kind is VpnSignalKind.PipeConnected or VpnSignalKind.PipeLost
            || (signal.Kind == VpnSignalKind.Error && signal.Error == BridgeErrors.Disabled);
        if (closesProxies) Interlocked.Increment(ref _pipeGeneration);
    }

    /// <param name="Generation">Verbindung zur Pipe, aus der der Proxy stammt.</param>
    /// <param name="ProfileDirectory">Profilordner dieses Edge; nach einer Übergabe wird auf ihn gewartet.</param>
    private sealed record EdgeSession(string Title, Process Process, ProxyLease? Lease, int Generation, string ProfileDirectory, long StartedAtMs);
}
