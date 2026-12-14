using System.Buffers;
using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using RatioVPN.Core.Net;

namespace RatioVPN.Core.Bridge;

/// <summary>
/// SOCKS5-Proxy auf 127.0.0.1 für ein Land (Browser von Ratio Console). Jede Verbindung nimmt den aktuellen Server des
/// Landes, löst Namen über dessen DNS auf und bekommt vor dem Verbinden eine Port-Regel auf diesen Tunnel.
/// </summary>
public sealed class Socks5Server : IAsyncDisposable
{
    public const int MaxClients = 256;
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan AcceptRetryDelay = TimeSpan.FromSeconds(1);
    private const long LocalAddressRefreshMs = 10_000;
    private const int MaxAddressesTried = 4;
    /// <summary>Begrüßung höchstens 257, Anfrage höchstens 262 Byte.</summary>
    private const int HandshakeBufferSize = 512;
    private const int PumpBufferSize = 16 * 1024;
    /// <summary>Socket.Close(0) schließt hart (RST statt FIN).</summary>
    private const int AbortiveCloseTimeout = 0;
    private const int IPv4Length = 4;
    private const byte ThisNetworkFirstOctet = 0;
    private const byte LoopbackFirstOctet = 127;
    private const byte MulticastFirstOctet = 224;

    private readonly IPortRules _rules;
    private readonly TunnelDns _dns;
    private readonly Func<string?> _currentTunnel;
    private readonly Action<string>? _log;
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    /// <summary>Wird nicht entsorgt: Client-Aufgaben lesen den Token noch kurz nach dem Beenden.</summary>
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<Socket, byte> _open = new();
    private readonly object _localLock = new();
    private HashSet<IPAddress>? _localAddresses;
    private long _localAddressesAt;
    private Task _acceptLoop = Task.CompletedTask;
    private int _clients;
    private int _disposed;

    /// <summary>So lange bleibt eine Port-Regel nach dem Schließen stehen, damit späte Pakete (FIN, ACK, RST) nicht direkt hinausgehen.</summary>
    internal TimeSpan RuleHold { get; init; } = TimeSpan.FromMinutes(4);

    /// <summary>Nur für Tests: Ziele auf 127.0.0.1 erlauben (lokaler Echo-Server).</summary>
    internal bool AllowLoopbackForTest { get; init; }

    /// <param name="currentTunnel">Aktuell zugeteilter, verbundener Server des Landes oder null, wenn keiner bereit ist.</param>
    public Socks5Server(IPortRules rules, TunnelDns dns, Func<string?> currentTunnel, Action<string>? log = null)
    {
        _rules = rules;
        _dns = dns;
        _currentTunnel = currentTunnel;
        _log = log;
    }

    /// <summary>Vom Betriebssystem gewählter Port (gültig nach <see cref="Start"/>).</summary>
    public int Port { get; private set; }

    public int ClientCount => Volatile.Read(ref _clients);

    public void Start()
    {
        // Unter Windows kann sonst ein anderes Programm denselben Port zusätzlich belegen und den Browser abfangen.
        if (OperatingSystem.IsWindows()) _listener.ExclusiveAddressUse = true;
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptLoop = AcceptLoopAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        _stop.Cancel();
        _listener.Stop();
        foreach (var socket in _open.Keys) CloseSocket(socket);
        await _acceptLoop.ConfigureAwait(false);
    }

    // ---------------- Annehmen ----------------

    private async Task AcceptLoopAsync()
    {
        var ct = _stop.Token;
        while (!ct.IsCancellationRequested)
        {
            Socket client;
            try
            {
                client = await _listener.AcceptSocketAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ct.IsCancellationRequested && ex is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                return;
            }
            catch (SocketException ex)
            {
                // Ein abgebrochener Verbindungsaufbau beendet nicht den Proxy; die Pause verhindert eine heiße Schleife.
                _log?.Invoke($"SOCKS5-Proxy: Annehmen fehlgeschlagen: {ex.SocketErrorCode}");
                if (!await DelayAsync(AcceptRetryDelay, ct).ConfigureAwait(false)) return;
                continue;
            }
            if (Interlocked.Increment(ref _clients) > MaxClients)
            {
                Interlocked.Decrement(ref _clients);
                client.Dispose();
                continue;
            }
            _ = ServeClientAsync(client);
        }
    }

    private static async Task<bool> DelayAsync(TimeSpan delay, CancellationToken ct)
    {
        try
        {
            await Task.Delay(delay, ct).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private async Task ServeClientAsync(Socket client)
    {
        _open[client] = 0;
        try
        {
            client.NoDelay = true;
            await RunClientAsync(client).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Läuft ohne Aufrufer: ein unerwarteter Fehler betrifft nur diese Verbindung und wird protokolliert.
            _log?.Invoke($"SOCKS5-Proxy: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            CloseSocket(client);
            Interlocked.Decrement(ref _clients);
        }
    }

    private async Task RunClientAsync(Socket client)
    {
        var handshake = await ReadHandshakeAsync(client).ConfigureAwait(false);
        if (handshake == null) return;
        var (request, early) = handshake.Value;

        var target = await OpenTargetAsync(request).ConfigureAwait(false);
        if (target.Remote == null)
        {
            await SendAsync(client, Socks5Handshake.BuildReply(target.Reply), _stop.Token).ConfigureAwait(false);
            return;
        }
        try
        {
            if (!await SendAsync(client, Socks5Handshake.BuildReply(Socks5Reply.Succeeded), _stop.Token).ConfigureAwait(false)) return;
            if (early.Length > 0 && !await SendAsync(target.Remote, early, _stop.Token).ConfigureAwait(false)) return;
            await PumpAsync(client, target.Remote).ConfigureAwait(false);
        }
        finally
        {
            CloseSocket(target.Remote);
            ScheduleRuleRemoval(target.LocalPort);
        }
    }

    // ---------------- Handshake ----------------

    /// <summary>Begrüßung und Anfrage lesen. null: Verbindung schließen (eine nötige Antwort ist schon gesendet).</summary>
    private async Task<(Socks5Request Request, byte[] Early)?> ReadHandshakeAsync(Socket client)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        timeout.CancelAfter(HandshakeTimeout);
        var ct = timeout.Token;
        var buffer = new byte[HandshakeBufferSize];

        int consumed = 0;
        byte method = Socks5Handshake.MethodNoAcceptable;
        var (status, filled) = await ReceiveUntilParsedAsync(client, buffer, 0,
            length => Socks5Handshake.ParseGreeting(buffer.AsSpan(0, length), out consumed, out method), ct).ConfigureAwait(false);
        if (status != Socks5ParseStatus.Ok) return null;
        if (!await SendAsync(client, Socks5Handshake.MethodReply(method), ct).ConfigureAwait(false)) return null;
        if (method != Socks5Handshake.MethodNoAuth) return null;
        Buffer.BlockCopy(buffer, consumed, buffer, 0, filled - consumed);
        filled -= consumed;

        Socks5Request? request = null;
        var reply = Socks5Reply.GeneralFailure;
        (status, filled) = await ReceiveUntilParsedAsync(client, buffer, filled,
            length => Socks5Handshake.ParseRequest(buffer.AsSpan(0, length), out consumed, out request, out reply), ct).ConfigureAwait(false);
        if (status == Socks5ParseStatus.Invalid) await SendAsync(client, Socks5Handshake.BuildReply(reply), ct).ConfigureAwait(false);
        if (status != Socks5ParseStatus.Ok) return null;
        return (request!, buffer.AsSpan(consumed, filled - consumed).ToArray());
    }

    /// <summary>Liest weiter, solange parse NeedMore meldet. Bleibt es dabei, ist die Verbindung zu, die Zeit um oder der Puffer voll.</summary>
    private static async Task<(Socks5ParseStatus Status, int Filled)> ReceiveUntilParsedAsync(
        Socket socket, byte[] buffer, int filled, Func<int, Socks5ParseStatus> parse, CancellationToken ct)
    {
        var status = parse(filled);
        while (status == Socks5ParseStatus.NeedMore && filled < buffer.Length)
        {
            int read = await ReceiveAsync(socket, buffer.AsMemory(filled), ct).ConfigureAwait(false);
            if (read == 0) break;
            filled += read;
            status = parse(filled);
        }
        return (status, filled);
    }

    // ---------------- Verbinden ----------------

    private readonly record struct Target(Socket? Remote, Socks5Reply Reply, ushort LocalPort)
    {
        public static Target Failed(Socks5Reply reply) => new(null, reply, 0);
    }

    private async Task<Target> OpenTargetAsync(Socks5Request request)
    {
        var tunnel = _currentTunnel();
        if (tunnel == null) return Target.Failed(Socks5Reply.GeneralFailure);

        var addresses = request.Address != null
            ? new[] { request.Address }
            : await _dns.ResolveAsync(tunnel, request.Host!, _stop.Token).ConfigureAwait(false);
        if (addresses.Count == 0) return Target.Failed(Socks5Reply.HostUnreachable);
        var allowed = addresses.Where(IsAllowedTarget).Take(MaxAddressesTried).ToList();
        if (allowed.Count == 0) return Target.Failed(Socks5Reply.NotAllowed);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        deadline.CancelAfter(ConnectTimeout);
        var reply = Socks5Reply.HostUnreachable;
        foreach (var address in allowed)
        {
            var target = await ConnectAsync(new IPEndPoint(address, request.Port), tunnel, deadline.Token).ConfigureAwait(false);
            if (target.Remote != null) return target;
            reply = target.Reply;
            if (reply == Socks5Reply.NotAllowed || deadline.IsCancellationRequested) break;
        }
        return Target.Failed(reply);
    }

    /// <summary>Socket an einen freien Port binden, Port-Regel setzen, erst dann verbinden.</summary>
    private async Task<Target> ConnectAsync(IPEndPoint endpoint, string tunnel, CancellationToken ct)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        _open[socket] = 0;
        ushort port = 0;
        bool hasRule = false;
        try
        {
            socket.Bind(new IPEndPoint(IPAddress.Any, 0));
            port = (ushort)((IPEndPoint)socket.LocalEndPoint!).Port;
            hasRule = _rules.AddPortRule(IpProto.Tcp, port, tunnel);
        }
        finally
        {
            if (!hasRule) CloseSocket(socket);
        }
        if (!hasRule) return Target.Failed(Socks5Reply.NotAllowed);

        try
        {
            await socket.ConnectAsync(endpoint, ct).ConfigureAwait(false);
            return new Target(socket, Socks5Reply.Succeeded, port);
        }
        catch (Exception ex) when (IsConnectionEnd(ex))
        {
            CloseSocket(socket);
            ScheduleRuleRemoval(port);
            return Target.Failed(ReplyFor(ex));
        }
    }

    private static Socks5Reply ReplyFor(Exception ex)
    {
        // Ohne SocketException war es der Abbruch nach ConnectTimeout: das Ziel hat nicht geantwortet.
        if (ex is not SocketException socketError) return Socks5Reply.HostUnreachable;
        return socketError.SocketErrorCode switch
        {
            SocketError.ConnectionRefused => Socks5Reply.ConnectionRefused,
            SocketError.NetworkUnreachable or SocketError.NetworkDown => Socks5Reply.NetworkUnreachable,
            SocketError.HostUnreachable or SocketError.HostDown or SocketError.TimedOut => Socks5Reply.HostUnreachable,
            _ => Socks5Reply.GeneralFailure,
        };
    }

    /// <summary>
    /// Ziele auf diesem Rechner erreicht der Proxy nie: Loopback fängt WinDivert nicht ab, eine Seite, deren Name auf
    /// 127.0.0.1 oder die eigene Adresse zeigt, käme sonst an lokale Dienste. 0.0.0.0/8, Multicast und Broadcast sind keine Ziele.
    /// </summary>
    private bool IsAllowedTarget(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        if (bytes.Length != IPv4Length || bytes[0] == ThisNetworkFirstOctet || bytes[0] >= MulticastFirstOctet) return false;
        if (bytes[0] == LoopbackFirstOctet) return AllowLoopbackForTest;
        return !IsOwnAddress(address);
    }

    private bool IsOwnAddress(IPAddress address)
    {
        lock (_localLock)
        {
            long now = Environment.TickCount64;
            if (_localAddresses == null || now - _localAddressesAt > LocalAddressRefreshMs)
            {
                _localAddresses = ReadOwnAddresses() ?? _localAddresses ?? new HashSet<IPAddress>();
                _localAddressesAt = now;
            }
            return _localAddresses.Contains(address);
        }
    }

    private HashSet<IPAddress>? ReadOwnAddresses()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Select(u => u.Address)
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork)
                .ToHashSet();
        }
        catch (NetworkInformationException ex)
        {
            _log?.Invoke($"SOCKS5-Proxy: eigene Adressen nicht lesbar: {ex.Message}");
            return null;
        }
    }

    // ---------------- Daten ----------------

    private async Task PumpAsync(Socket client, Socket remote)
    {
        var up = CopyAsync(client, remote, _stop.Token);
        var down = CopyAsync(remote, client, _stop.Token);
        await Task.WhenAny(up, down).ConfigureAwait(false);
        // Endet eine Richtung, ist die Verbindung vorbei: beide schließen, damit auch die andere Kopie aufwacht.
        CloseSocket(client);
        CloseSocket(remote);
        await Task.WhenAll(up, down).ConfigureAwait(false);
    }

    private static async Task CopyAsync(Socket from, Socket to, CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(PumpBufferSize);
        try
        {
            while (true)
            {
                int read = await ReceiveAsync(from, buffer, ct).ConfigureAwait(false);
                if (read == 0 || !await SendAsync(to, buffer.AsMemory(0, read), ct).ConfigureAwait(false)) return;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>Liest, was ankommt; 0 bei Ende, Abbruch oder Fehler der Verbindung.</summary>
    private static async Task<int> ReceiveAsync(Socket socket, Memory<byte> buffer, CancellationToken ct)
    {
        try
        {
            return await socket.ReceiveAsync(buffer, SocketFlags.None, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsConnectionEnd(ex))
        {
            return 0;
        }
    }

    /// <summary>Sendet alles; false bei Ende, Abbruch oder Fehler der Verbindung.</summary>
    private static async Task<bool> SendAsync(Socket socket, ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        try
        {
            while (!data.IsEmpty)
            {
                int sent = await socket.SendAsync(data, SocketFlags.None, ct).ConfigureAwait(false);
                data = data[sent..];
            }
            return true;
        }
        catch (Exception ex) when (IsConnectionEnd(ex))
        {
            return false;
        }
    }

    private static bool IsConnectionEnd(Exception ex) => ex is SocketException or OperationCanceledException or ObjectDisposedException;

    private void CloseSocket(Socket socket)
    {
        _open.TryRemove(socket, out _);
        // Nach dem Beenden des Proxys enden gleich auch Paketumleitung und Tunnel: ein FIN bliebe unbestätigt, und Windows
        // wiederholte es dann direkt mit der echten IP. Ein RST geht noch durch den Tunnel und lässt keinen Verbindungsrest zurück.
        if (Volatile.Read(ref _disposed) == 1) socket.Close(AbortiveCloseTimeout);
        else socket.Dispose();
    }

    // ---------------- Port-Regeln ----------------

    private void ScheduleRuleRemoval(ushort port) => _ = RemoveRuleLaterAsync(port);

    /// <summary>Bewusst ohne Abbruch beim Beenden des Proxys: auch dann dürfen späte Pakete nicht direkt hinausgehen.</summary>
    private async Task RemoveRuleLaterAsync(ushort port)
    {
        await Task.Delay(RuleHold).ConfigureAwait(false);
        try
        {
            _rules.RemovePortRule(IpProto.Tcp, port);
        }
        catch (Exception ex)
        {
            // Läuft ohne Aufrufer im Hintergrund: ein Fehler darf nicht unbeobachtet verschwinden.
            _log?.Invoke($"SOCKS5-Proxy: Port-Regel {port} ließ sich nicht entfernen: {ex.Message}");
        }
    }
}
