using System;
using System.Threading.Tasks;
using RatioVPN.Core;
using RatioVPN.Core.Bridge;

namespace RatioVPN.App.Bridge;

/// <summary>
/// Anbindung von Ratio Console: Host auf Basis von VpnController und Takt, Protokoll und Pipe. Läuft, solange Ratio VPN läuft
/// (Oberfläche oder Hintergrund); ohne „Ratio Console erlauben“ beantwortet sie nur hello.
/// </summary>
internal sealed class ConsoleBridge
{
    /// <summary>So lange darf das Schließen von Pipe und Proxys beim Beenden dauern.</summary>
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(3);

    private readonly BridgeHost _host;
    private readonly BridgeService _service;
    private readonly PipeServer _pipe;
    private readonly Action<string> _log;

    public ConsoleBridge(VpnController controller, ControllerLoop loop, Action<string> log)
    {
        _log = log;
        _host = new BridgeHost(new VpnBridgeController(controller, loop.AutoPilot), loop, log);
        _service = new BridgeService(_host, log);
        _pipe = new PipeServer(_service, log);
    }

    public void Start() => _pipe.Start();

    /// <summary>
    /// Wartet höchstens <see cref="StopTimeout"/>: Beim Beenden blockiert der Aufrufer den Takt-Thread, eine Anfrage, die
    /// gerade darauf wartet, käme sonst nie zurück.
    /// </summary>
    public void Stop()
    {
        try
        {
            if (!StopAsync().Wait(StopTimeout)) _log("Ratio Console: Pipe und Proxys schließen dauert zu lange, Ratio VPN beendet sich trotzdem");
        }
        catch (AggregateException ex)
        {
            _log("Ratio Console: Schließen fehlgeschlagen: " + ex.InnerException?.Message);
        }
        _host.Dispose();
    }

    private async Task StopAsync()
    {
        await _pipe.DisposeAsync().ConfigureAwait(false);
        await _service.DisposeAsync().ConfigureAwait(false);
    }
}
