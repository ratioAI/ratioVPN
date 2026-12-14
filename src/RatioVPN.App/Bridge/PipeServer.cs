using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using RatioVPN.Core.Bridge;

namespace RatioVPN.App.Bridge;

/// <summary>
/// Named Pipe „ratiovpn-control“ für Ratio Console mit bis zu vier Verbindungen gleichzeitig. Öffnen dürfen sie SYSTEM,
/// Administratoren und angemeldete Benutzer; über das Netzwerk niemand. Was über die Pipe kommt, prüft der BridgeService.
/// </summary>
internal sealed class PipeServer : IAsyncDisposable
{
    public const string PipeName = "ratiovpn-control";
    private const int MaxClients = 4;
    /// <summary>Wartezeit, wenn sich die Pipe nicht anlegen lässt oder eine Verbindung unerwartet scheitert.</summary>
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    private readonly BridgeService _service;
    private readonly Action<string> _log;
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Task> _slots = new();
    private int _failuresInRow;

    public PipeServer(BridgeService service, Action<string> log)
    {
        _service = service;
        _log = log;
    }

    public void Start()
    {
        for (int i = 0; i < MaxClients; i++) _slots.Add(Task.Run(() => RunSlotAsync(_stop.Token)));
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        await Task.WhenAll(_slots).ConfigureAwait(false);
        _stop.Dispose();
    }

    /// <summary>Ein Platz für eine Verbindung: Pipe anlegen, auf Ratio Console warten, bedienen, von vorn.</summary>
    private async Task RunSlotAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await ServeOneAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Name belegt, alle Instanzen vergeben oder Pipe-Fehler: nicht aufgeben, nur den ersten Fehler in Folge protokollieren.
                if (Interlocked.Increment(ref _failuresInRow) == 1) _log($"Ratio Console: Pipe nicht verfügbar: {ex.GetType().Name}: {ex.Message}");
                if (!await DelayAsync(ct).ConfigureAwait(false)) return;
            }
        }
    }

    private async Task ServeOneAsync(CancellationToken ct)
    {
        await using var pipe = NamedPipeServerStreamAcl.Create(PipeName, PipeDirection.InOut, MaxClients, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous, 0, 0, CreateSecurity());
        await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
        Interlocked.Exchange(ref _failuresInRow, 0);
        await BridgeStream.ServeAsync(pipe, _service, _log, ct).ConfigureAwait(false);
    }

    private static async Task<bool> DelayAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(RetryDelay, ct).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>SYSTEM und Administratoren voll, interaktiv angemeldete Benutzer lesen und schreiben, Netzwerk verweigert.</summary>
    private static PipeSecurity CreateSecurity()
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.InteractiveSid, null),
            PipeAccessRights.ReadWrite, AccessControlType.Allow));
        return security;
    }
}
