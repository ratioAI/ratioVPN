using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using RatioVPN.Core.Bridge;

/// <summary>Datenstrom, dessen Schreiben scheitert: das Lesen wartet, bis jemand den Strom schließt.</summary>
sealed class BrokenWriteStream : Stream
{
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private byte[]? _pending;

    public BrokenWriteStream(string input) => _pending = input.Length > 0 ? Encoding.UTF8.GetBytes(input) : null;

    public bool IsClosed => _closed.Task.IsCompleted;

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        if (_pending is { } pending)
        {
            _pending = null;
            pending.CopyTo(buffer);
            return pending.Length;
        }
        await _closed.Task.WaitAsync(ct);
        throw new ObjectDisposedException(nameof(BrokenWriteStream));
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) =>
        ValueTask.FromException(new IOException("Gegenseite weg"));

    protected override void Dispose(bool disposing)
    {
        _closed.TrySetResult();
        base.Dispose(disposing);
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

static partial class BridgeTests
{
    /// <summary>Verbindung über TCP auf 127.0.0.1 statt der Named Pipe: Ratio VPN liest, der Test schreibt wie Ratio Console.</summary>
    sealed class StreamClient : IAsyncDisposable
    {
        private readonly TcpListener _listener;
        private readonly TcpClient _client;
        private readonly StreamReader _reader;
        public readonly NetworkStream Stream;
        public readonly Task Served;

        private StreamClient(TcpListener listener, TcpClient client, Task served)
        {
            _listener = listener;
            _client = client;
            Stream = client.GetStream();
            _reader = new StreamReader(Stream, new UTF8Encoding(false));
            Served = served;
        }

        public static async Task<StreamClient> OpenAsync(BridgeService service, List<string> log)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var accept = listener.AcceptTcpClientAsync();
            var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
            var server = await accept;
            var served = Task.Run(async () =>
            {
                using (server) await BridgeStream.ServeAsync(server.GetStream(), service, l => { lock (log) log.Add(l); }, CancellationToken.None);
            });
            return new StreamClient(listener, client, served);
        }

        public Task SendAsync(string text) => Stream.WriteAsync(Encoding.UTF8.GetBytes(text)).AsTask();

        public Task SendAsync(byte[] bytes) => Stream.WriteAsync(bytes).AsTask();

        public async Task<string?> NextAsync(int ms = 3000)
        {
            var line = _reader.ReadLineAsync();
            return await Task.WhenAny(line, Task.Delay(ms)) == line ? line.Result : null;
        }

        public async Task<JsonElement> NextJsonAsync() => JsonDocument.Parse(await NextAsync() ?? "{}").RootElement.Clone();

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await Task.WhenAny(Served, Task.Delay(3000));
            _listener.Stop();
        }
    }

    static async Task StreamFraming(Checker Check)
    {
        Console.WriteLine("Konsole – Zeilen über den Datenstrom (Pipe):");
        var host = new FakeBridgeHost();
        host.SetConnections(new BridgeConnectionInfo("de", "DE-1", "DE", BridgeConnectionState.Connected, "185.1.1.1", IPAddress.Loopback));
        host.Current["DE"] = "de";
        await using var service = new BridgeService(host);
        var log = new List<string>();

        await using (var client = await StreamClient.OpenAsync(service, log))
        {
            await client.SendAsync("{\"id\":1,\"op\":\"hello\"}\n");
            var hello = await client.NextJsonAsync();
            Check("hello über den Datenstrom", hello.GetProperty("id").GetInt64() == 1 && hello.GetProperty("version").GetInt32() == 1);

            await client.SendAsync("{\"id\":2,\"op\":\"status\"}\r\n{\"id\":3,\"op\":\"hello\"}\n");
            var two = await client.NextJsonAsync();
            var three = await client.NextJsonAsync();
            Check("\\r\\n und zwei Zeilen in einem Paket, Antworten in Reihenfolge",
                two.GetProperty("id").GetInt64() == 2 && two.GetProperty("ok").GetBoolean() && three.GetProperty("id").GetInt64() == 3);

            await client.SendAsync("{\"id\":4,");
            await Task.Delay(50);
            await client.SendAsync("\"op\":\"hello\"}\n");
            Check("Zeile über zwei Pakete verteilt", (await client.NextJsonAsync()).GetProperty("id").GetInt64() == 4);

            var huge = new byte[BridgeProtocol.MaxLineBytes + 1];
            Array.Fill(huge, (byte)'a');
            await client.SendAsync(huge);
            await client.SendAsync("\n{\"id\":5,\"op\":\"hello\"}\n");
            var tooLong = await client.NextJsonAsync();
            var after = await client.NextJsonAsync();
            Check("64 KiB + 1 Byte: too-long ohne id, danach geht es weiter",
                tooLong.GetProperty("error").GetString() == BridgeErrors.TooLong && tooLong.GetProperty("id").ValueKind == JsonValueKind.Null
                && after.GetProperty("id").GetInt64() == 5);

            var exact = new byte[BridgeProtocol.MaxLineBytes + 2];
            Array.Fill(exact, (byte)' ');
            exact[0] = (byte)'x';
            exact[^2] = (byte)'\r';
            exact[^1] = (byte)'\n';
            await client.SendAsync(exact);
            Check("Genau 64 KiB mit \\r\\n: kein too-long, sondern Prüfung des Inhalts",
                (await client.NextJsonAsync()).GetProperty("error").GetString() == BridgeErrors.BadRequest);

            await client.SendAsync(new byte[] { (byte)'{', 0xC3, 0x28, 0xFF, (byte)'}', (byte)'\n' });
            Check("Ungültiges UTF-8 → bad-request, Verbindung bleibt offen",
                (await client.NextJsonAsync()).GetProperty("error").GetString() == BridgeErrors.BadRequest);

            await client.SendAsync("{\"id\":6,\"op\":\"assign\",\"country\":\"DE\"}\n");
            var assign = await client.NextJsonAsync();
            Check("assign über den Datenstrom öffnet einen Proxy", assign.GetProperty("ok").GetBoolean() && service.ProxyPorts.Count == 1);
            await client.SendAsync("{\"id\":7,\"op\":\"hello\"}");
        }
        Check("Gegenseite trennt: Sitzung zu, Proxy geschlossen, unvollständige letzte Zeile verworfen",
            WaitFor(() => service.ProxyPorts.Count == 0, 3000), $"{service.ProxyPorts.Count}");

        var broken = new BrokenWriteStream("{\"id\":1,\"op\":\"hello\"}\n");
        var serve = BridgeStream.ServeAsync(broken, service, l => { lock (log) log.Add(l); }, CancellationToken.None);
        bool ended = await Task.WhenAny(serve, Task.Delay(3000)) == serve;
        Check("Schreiben scheitert: Strom wird geschlossen, die Sitzung endet", ended && broken.IsClosed);
        lock (log) Check("Ende der Verbindung wird protokolliert", log.Any(l => l.StartsWith("Ratio Console: Verbindung beendet")), string.Join(" | ", log));

        using var stop = new CancellationTokenSource();
        var waiting = new BrokenWriteStream("");
        var cancelled = BridgeStream.ServeAsync(waiting, service, null, stop.Token);
        stop.Cancel();
        Check("Beenden von Ratio VPN bricht das Lesen ab", await Task.WhenAny(cancelled, Task.Delay(3000)) == cancelled);
    }
}
