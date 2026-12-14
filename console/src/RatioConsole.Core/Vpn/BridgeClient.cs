using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;

namespace RatioConsole.Core.Vpn;

/// <summary>
/// Client für das Pipe-Protokoll von Ratio VPN über einen beliebigen Duplex-Stream. Anfragen tragen eine ID, die
/// Antworten werden ihr zugeordnet; Ereignisse gehen an den Rückruf. Eine zu lange Zeile beendet die Verbindung,
/// weil danach nicht mehr sicher ist, wo die nächste Nachricht beginnt.
/// </summary>
public sealed class BridgeClient : IAsyncDisposable
{
    public static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(5);
    private const int ReadChunkBytes = 4096;
    private const byte NewLine = BridgeMessages.LineEnd;
    private const byte CarriageReturn = (byte)'\r';

    private readonly Stream _stream;
    private readonly Action<BridgeEvent> _onEvent;
    private readonly Action<string>? _log;
    private readonly TimeSpan _requestTimeout;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly ConcurrentDictionary<long, TaskCompletionSource<BridgeReply>> _pending = new();
    private readonly CancellationTokenSource _closing = new();
    private readonly TaskCompletionSource _disconnected = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly MemoryStream _line = new();
    private Task _readLoop = Task.CompletedTask;
    private long _lastId;
    private int _isClosed;

    /// <param name="onEvent">Läuft auf dem Lese-Thread und muss schnell zurückkehren.</param>
    public BridgeClient(Stream stream, Action<BridgeEvent> onEvent, Action<string>? log = null, TimeSpan? requestTimeout = null)
    {
        _stream = stream;
        _onEvent = onEvent;
        _log = log;
        _requestTimeout = requestTimeout ?? DefaultRequestTimeout;
    }

    public bool IsConnected => Volatile.Read(ref _isClosed) == 0;

    /// <summary>Endet, sobald die Verbindung weg ist (Gegenseite geschlossen, Fehler, zu lange Zeile, Dispose).</summary>
    public Task Disconnected => _disconnected.Task;

    public void Start() => _readLoop = Task.Run(ReadLoopAsync);

    public async Task<BridgeHello> HelloAsync(CancellationToken cancellationToken = default) =>
        BridgeMessages.ReadHello(await RequestAsync(BridgeOps.Hello, null, cancellationToken).ConfigureAwait(false));

    public async Task<BridgeStatus> StatusAsync(CancellationToken cancellationToken = default) =>
        BridgeMessages.ReadStatus(await RequestAsync(BridgeOps.Status, null, cancellationToken).ConfigureAwait(false));

    public Task SubscribeAsync(CancellationToken cancellationToken = default) =>
        RequestAsync(BridgeOps.Subscribe, null, cancellationToken);

    public Task ConnectAsync(string country, CancellationToken cancellationToken = default) =>
        RequestAsync(BridgeOps.Connect, CountryArgs(country), cancellationToken);

    public async Task<ProxyLease> AssignAsync(string country, CancellationToken cancellationToken = default) =>
        BridgeMessages.ReadLease(await RequestAsync(BridgeOps.Assign, CountryArgs(country), cancellationToken).ConfigureAwait(false), country);

    public Task ReleaseAsync(int port, CancellationToken cancellationToken = default)
    {
        if (port is < BridgeMessages.MinPort or > BridgeMessages.MaxPort) throw new ArgumentOutOfRangeException(nameof(port));
        return RequestAsync(BridgeOps.Release, new Dictionary<string, object> { ["port"] = port }, cancellationToken);
    }

    public async Task<bool> SetKillSwitchAsync(bool on, CancellationToken cancellationToken = default) =>
        BridgeMessages.ReadKillSwitch(await RequestAsync(BridgeOps.KillSwitch, new Dictionary<string, object> { ["on"] = on }, cancellationToken)
            .ConfigureAwait(false));

    /// <summary>Schickt eine Anfrage und wartet auf die Antwort mit derselben ID.</summary>
    /// <exception cref="TimeoutException">Keine Antwort innerhalb der Frist.</exception>
    /// <exception cref="BridgeDisabledException">„Ratio Console erlauben“ ist aus.</exception>
    /// <exception cref="BridgeException">Ratio VPN hat mit einem anderen Fehler geantwortet.</exception>
    /// <exception cref="IOException">Die Verbindung ist weg.</exception>
    public async Task<JsonElement> RequestAsync(string op, IReadOnlyDictionary<string, object>? args, CancellationToken cancellationToken = default)
    {
        long id = Interlocked.Increment(ref _lastId);
        var answer = new TaskCompletionSource<BridgeReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = answer;
        try
        {
            if (!IsConnected) throw Gone();
            await WriteLineAsync(BridgeMessages.RequestLine(id, op, args), cancellationToken).ConfigureAwait(false);
            var reply = await answer.Task.WaitAsync(_requestTimeout, cancellationToken).ConfigureAwait(false);
            if (reply.IsOk) return reply.Body;
            throw reply.Error == BridgeErrors.Disabled ? new BridgeDisabledException() : new BridgeException(reply.Error ?? BridgeErrors.Failed);
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    /// <summary>Sperre und Abbruchquelle bleiben bestehen, damit eine gleichzeitige Anfrage sauber mit IOException endet.</summary>
    public async ValueTask DisposeAsync()
    {
        Close();
        await _readLoop.ConfigureAwait(false);
    }

    private static Dictionary<string, object> CountryArgs(string country)
    {
        if (!BridgeMessages.IsCountryCode(country)) throw new ArgumentException("Ländercode aus zwei Großbuchstaben erwartet", nameof(country));
        return new Dictionary<string, object> { ["country"] = country };
    }

    private static IOException Gone() => new("Verbindung zu Ratio VPN getrennt");

    /// <summary>
    /// Eine Zeile je Sperre, damit sich gleichzeitige Anfragen nicht vermischen. Liest Ratio VPN nicht mehr, blockiert
    /// das Schreiben; nach der Frist wird die Verbindung deshalb getrennt und neu aufgebaut.
    /// </summary>
    private async Task WriteLineAsync(byte[] line, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(_requestTimeout);
        try
        {
            await _writeLock.WaitAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("Ratio VPN nimmt keine Anfragen an");
        }
        try
        {
            await _stream.WriteAsync(line, limit.Token).ConfigureAwait(false);
            await _stream.FlushAsync(limit.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // Eine halb geschriebene Zeile verdirbt alle folgenden.
            Close();
            throw Gone();
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task ReadLoopAsync()
    {
        var chunk = new byte[ReadChunkBytes];
        try
        {
            while (true)
            {
                int read = await _stream.ReadAsync(chunk, _closing.Token).ConfigureAwait(false);
                if (read == 0 || !Consume(chunk.AsSpan(0, read))) return;
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // Nach Close oder Dispose ist das Ende gewollt; sonst ist die Gegenseite weg, und der Grund gehört ins Protokoll.
            if (!_closing.IsCancellationRequested) _log?.Invoke($"Ratio VPN: Pipe getrennt: {ex.Message}");
        }
        finally
        {
            Close();
        }
    }

    /// <returns>false, wenn eine Zeile die Höchstlänge überschreitet.</returns>
    private bool Consume(ReadOnlySpan<byte> data)
    {
        while (!data.IsEmpty)
        {
            int end = data.IndexOf(NewLine);
            var part = end < 0 ? data : data[..end];
            if (_line.Length + part.Length > BridgeMessages.MaxLineBytes)
            {
                _log?.Invoke($"Ratio VPN: Zeile länger als {BridgeMessages.MaxLineBytes} Bytes, Verbindung getrennt");
                return false;
            }
            _line.Write(part);
            if (end < 0) return true;
            HandleLine();
            data = data[(end + 1)..];
        }
        return true;
    }

    private void HandleLine()
    {
        var bytes = _line.GetBuffer().AsSpan(0, (int)_line.Length);
        if (!bytes.IsEmpty && bytes[^1] == CarriageReturn) bytes = bytes[..^1];
        string text;
        try
        {
            text = BridgeMessages.StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            _log?.Invoke("Ratio VPN: Zeile ist kein gültiges UTF-8, verworfen");
            return;
        }
        finally
        {
            _line.SetLength(0);
        }
        if (text.Length == 0) return;
        if (!BridgeMessages.TryParse(text, out var reply, out var ev))
        {
            _log?.Invoke("Ratio VPN: unlesbare Zeile verworfen");
            return;
        }
        if (reply is not null && _pending.TryGetValue(reply.Id, out var answer)) answer.TrySetResult(reply);
        if (ev is not null) Deliver(ev);
    }

    private void Deliver(BridgeEvent ev)
    {
        try
        {
            _onEvent(ev);
        }
        catch (Exception ex)
        {
            // Ein Fehler beim Empfänger darf die Leseschleife nicht beenden, sonst kämen keine Antworten mehr an.
            _log?.Invoke($"Ratio VPN: Ereignis {ev.Kind} nicht verarbeitet: {ex.Message}");
        }
    }

    /// <summary>Genau einmal: Stream schließen und alle offenen Anfragen mit IOException beenden.</summary>
    private void Close()
    {
        if (Interlocked.Exchange(ref _isClosed, 1) == 1) return;
        _closing.Cancel();
        try
        {
            _stream.Dispose();
        }
        catch (IOException ex)
        {
            // Eine schon gebrochene Pipe kann beim Schließen noch einen Fehler melden; getrennt ist sie so oder so.
            _log?.Invoke($"Ratio VPN: Pipe beim Schließen: {ex.Message}");
        }
        foreach (var answer in _pending.Values) answer.TrySetException(Gone());
        _disconnected.TrySetResult();
    }
}
