using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using RatioConsole.Core.Vpn;

namespace RatioConsole.Tests.Vpn;

/// <summary>Stream mit getrennter Lese- und Schreibseite, wie eine Named Pipe aus Sicht eines Endes.</summary>
internal sealed class DuplexStream(Stream readSide, Stream writeSide) : Stream
{
    public override bool CanRead => true;
    public override bool CanWrite => true;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override int Read(byte[] buffer, int offset, int count) => readSide.Read(buffer, offset, count);

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        readSide.ReadAsync(buffer, cancellationToken);

    public override void Write(byte[] buffer, int offset, int count) => writeSide.Write(buffer, offset, count);

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
        writeSide.WriteAsync(buffer, cancellationToken);

    public override void Flush() => writeSide.Flush();

    public override Task FlushAsync(CancellationToken cancellationToken) => writeSide.FlushAsync(cancellationToken);

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            readSide.Dispose();
            writeSide.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>Leseseite, die nie Daten liefert und meldet, sobald jemand auf sie wartet.</summary>
internal sealed class StallingStream : Stream
{
    private readonly TaskCompletionSource _readStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task ReadStarted => _readStarted.Task;
    public override bool CanRead => true;
    public override bool CanWrite => false;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        _readStarted.TrySetResult();
        await Task.Delay(Timeout.Infinite, cancellationToken);
        return 0;
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}

/// <summary>Gegenseite im Speicher: liest Anfragen des Clients und schickt Zeilen zurück.</summary>
internal sealed class FakeBridgeServer
{
    private readonly Pipe _toClient = new();
    private readonly Pipe _fromClient = new();
    private readonly StreamReader _requests;

    public FakeBridgeServer()
    {
        ClientStream = new DuplexStream(_toClient.Reader.AsStream(), _fromClient.Writer.AsStream());
        _requests = new StreamReader(_fromClient.Reader.AsStream(), Encoding.UTF8);
    }

    public Stream ClientStream { get; }

    public async Task<JsonElement> ReadRequestAsync()
    {
        var line = await _requests.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(line);
        return JsonDocument.Parse(line).RootElement.Clone();
    }

    public async Task SendAsync(string line)
    {
        await _toClient.Writer.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"));
    }

    public async Task SendRawAsync(byte[] bytes)
    {
        await _toClient.Writer.WriteAsync(bytes);
    }

    /// <summary>Der Client bekommt beim nächsten Lesen diesen Fehler, wie bei einer gebrochenen Pipe.</summary>
    public void Break(Exception error) => _toClient.Writer.Complete(error);
}

public class BridgeClientTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task Client_MatchesResponsesById()
    {
        var server = new FakeBridgeServer();
        await using var client = new BridgeClient(server.ClientStream, _ => { });
        client.Start();

        var hello = client.HelloAsync();
        var assign = client.AssignAsync("DE");
        var first = await server.ReadRequestAsync();
        var second = await server.ReadRequestAsync();
        Assert.Equal("hello", first.GetProperty("op").GetString());
        Assert.Equal("assign", second.GetProperty("op").GetString());
        Assert.Equal("DE", second.GetProperty("country").GetString());
        Assert.NotEqual(first.GetProperty("id").GetInt64(), second.GetProperty("id").GetInt64());

        // Antworten in umgekehrter Reihenfolge: jede muss trotzdem bei ihrer Anfrage landen.
        await server.SendAsync($$"""{"id":{{second.GetProperty("id").GetInt64()}},"ok":true,"port":51234,"tunnel":"wg-DE-275","publicIp":"185.107.56.12"}""");
        await server.SendAsync($$"""{"id":{{first.GetProperty("id").GetInt64()}},"ok":true,"version":1,"app":"3.1.0","enabled":true}""");

        var lease = await assign.WaitAsync(Patience);
        var info = await hello.WaitAsync(Patience);
        Assert.Equal(new ProxyLease(51234, "DE", "wg-DE-275", "185.107.56.12"), lease);
        Assert.Equal(new BridgeHello(1, "3.1.0", IsEnabled: true), info);
    }

    [Fact]
    public async Task Client_DeliversEvents()
    {
        var server = new FakeBridgeServer();
        var received = new TaskCompletionSource<BridgeEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var client = new BridgeClient(server.ClientStream, ev => received.TrySetResult(ev));
        client.Start();

        await server.SendAsync("""{"event":"down","country":"DE"}""");

        var ev = await received.Task.WaitAsync(Patience);
        Assert.Equal(BridgeEventKind.Down, ev.Kind);
        Assert.Equal("DE", ev.Country);
    }

    [Fact]
    public async Task Client_TimesOut()
    {
        var server = new FakeBridgeServer();
        await using var client = new BridgeClient(server.ClientStream, _ => { }, requestTimeout: TimeSpan.FromMilliseconds(100));
        client.Start();

        await Assert.ThrowsAsync<TimeoutException>(() => client.StatusAsync());

        // Eine verspätete Antwort stört die nächste Anfrage nicht.
        var late = await server.ReadRequestAsync();
        await server.SendAsync($$"""{"id":{{late.GetProperty("id").GetInt64()}},"ok":true,"killSwitch":true,"connections":[],"proxies":[]}""");
        var next = client.SubscribeAsync();
        var request = await server.ReadRequestAsync();
        await server.SendAsync($$"""{"id":{{request.GetProperty("id").GetInt64()}},"ok":true}""");
        await next.WaitAsync(Patience);
        Assert.True(client.IsConnected);
    }

    [Fact]
    public async Task Client_RejectsOversizedLine()
    {
        var server = new FakeBridgeServer();
        await using var client = new BridgeClient(server.ClientStream, _ => { });
        client.Start();
        var pending = client.StatusAsync();
        await server.ReadRequestAsync();

        await server.SendRawAsync(Encoding.UTF8.GetBytes(new string('x', BridgeMessages.MaxLineBytes + 1)));

        await client.Disconnected.WaitAsync(Patience);
        Assert.False(client.IsConnected);
        await Assert.ThrowsAsync<IOException>(() => pending);
    }

    [Fact]
    public async Task Client_LogsWhyThePipeBroke()
    {
        var server = new FakeBridgeServer();
        var log = new ConcurrentQueue<string>();
        await using var client = new BridgeClient(server.ClientStream, _ => { }, log.Enqueue);
        client.Start();

        server.Break(new IOException("Pipe ist gebrochen"));

        await client.Disconnected.WaitAsync(Patience);
        Assert.Contains(log, line => line.Contains("Pipe ist gebrochen", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Client_DisposeIsNoBreak()
    {
        var reading = new StallingStream();
        var log = new ConcurrentQueue<string>();
        var client = new BridgeClient(new DuplexStream(reading, Stream.Null), _ => { }, log.Enqueue);
        client.Start();
        await reading.ReadStarted.WaitAsync(Patience);

        await client.DisposeAsync();

        Assert.Empty(log);
    }

    [Fact]
    public async Task Client_DisabledError()
    {
        var server = new FakeBridgeServer();
        await using var client = new BridgeClient(server.ClientStream, _ => { });
        client.Start();

        var status = client.StatusAsync();
        var request = await server.ReadRequestAsync();
        await server.SendAsync($$"""{"id":{{request.GetProperty("id").GetInt64()}},"ok":false,"error":"disabled"}""");

        var error = await Assert.ThrowsAsync<BridgeDisabledException>(() => status);
        Assert.Equal(BridgeErrors.Disabled, error.Error);
    }

    [Fact]
    public async Task Client_ReadsStatus()
    {
        var server = new FakeBridgeServer();
        await using var client = new BridgeClient(server.ClientStream, _ => { });
        client.Start();

        var status = client.StatusAsync();
        var request = await server.ReadRequestAsync();
        await server.SendAsync($$"""
            {"id":{{request.GetProperty("id").GetInt64()}},"ok":true,"killSwitch":true,
             "connections":[{"id":"1","name":"wg-DE-275","country":"DE","state":"connected","publicIp":"185.107.56.12"},
                            {"id":"2","name":"wg-NL-12","country":"NL","state":"weird","publicIp":"kein ip"}],
             "proxies":[{"port":51234,"country":"DE","tunnel":"1","state":"connected"}]}
            """.ReplaceLineEndings(""));

        var result = await status.WaitAsync(Patience);
        Assert.True(result.KillSwitch);
        Assert.Equal(new VpnConnection("1", "wg-DE-275", "DE", "connected", "185.107.56.12"), result.Connections[0]);
        Assert.Equal(new VpnConnection("2", "wg-NL-12", "NL", "off", null), result.Connections[1]);
        Assert.Equal(new BridgeProxy(51234, "DE", "1", "connected"), Assert.Single(result.Proxies));
    }
}

public class BridgeStatusTests
{
    private static BridgeStatus Status(params VpnConnection[] connections) =>
        new(KillSwitch: true, connections, [new BridgeProxy(51234, "DE", "2", "connected")]);

    [Fact]
    public void Snapshot_PrefersTheProxyTunnel()
    {
        var status = Status(
            new VpnConnection("1", "wg-DE-1", "DE", "connected", "185.0.0.1"),
            new VpnConnection("2", "wg-DE-2", "DE", "connected", "185.0.0.2"));

        Assert.Equal(new VpnSnapshot(VpnState.Connected, "DE", "185.0.0.2", "wg-DE-2"), status.SnapshotFor("DE"));
    }

    [Fact]
    public void Snapshot_ConnectingDownAndNoServer()
    {
        var status = Status(
            new VpnConnection("1", "wg-DE-1", "DE", "connecting", null),
            new VpnConnection("3", "wg-NL-1", "NL", "off", null));

        Assert.Equal(VpnState.Connecting, status.SnapshotFor("DE").State);
        Assert.Equal(VpnState.Down, status.SnapshotFor("NL").State);
        Assert.Null(status.SnapshotFor("NL").Problem);
        Assert.Equal(new VpnSnapshot(VpnState.Down, "CH", Problem: BridgeErrors.NoServer), status.SnapshotFor("CH"));
    }

    [Fact]
    public void Snapshot_WaitsUntilTheProxyHasAServer()
    {
        // Nach dem Start von Ratio VPN ist der Server bereit, sein Land aber noch nicht bestätigt: der Proxy lehnt ab.
        var status = new BridgeStatus(KillSwitch: true,
            [new VpnConnection("1", "wg-DE-1", "DE", "connected", "185.0.0.1")],
            [new BridgeProxy(51234, "DE", null, "down")]);

        Assert.Equal(new VpnSnapshot(VpnState.Connecting, "DE", TunnelName: "wg-DE-1"), status.SnapshotFor("DE"));
    }

    [Fact]
    public void Snapshot_ProxyWithoutServerAndNoConnectionIsDown()
    {
        var status = new BridgeStatus(KillSwitch: true,
            [new VpnConnection("1", "wg-DE-1", "DE", "down", null)],
            [new BridgeProxy(51234, "DE", null, "down")]);

        Assert.Equal(new VpnSnapshot(VpnState.Down, "DE"), status.SnapshotFor("DE"));
    }

    [Fact]
    public void Snapshot_WithoutProxyAnyConnectedServerCounts()
    {
        var status = Status(
            new VpnConnection("2", "wg-DE-2", "DE", "connected", "185.0.0.2"),
            new VpnConnection("3", "wg-NL-1", "NL", "connected", "146.70.0.1"));

        Assert.Equal(new VpnSnapshot(VpnState.Connected, "NL", "146.70.0.1", "wg-NL-1"), status.SnapshotFor("NL"));
    }
}
