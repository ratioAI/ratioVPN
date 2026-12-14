using System.Text;

namespace RatioVPN.Core.Bridge;

/// <summary>
/// Eine Verbindung von Ratio Console über einen Datenstrom (in der App die Named Pipe): liest UTF-8-Zeilen, beantwortet sie
/// der Reihe nach und beendet die Sitzung, wenn die Gegenseite geht. Zu lange Zeilen werden verworfen und mit Fehler
/// beantwortet; die Verbindung bleibt offen.
/// </summary>
public static class BridgeStream
{
    /// <summary>So lange darf eine Zeile beim Schreiben hängen; liest die Gegenseite nicht mehr, wird getrennt.</summary>
    private static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(10);

    public static async Task ServeAsync(Stream stream, BridgeService service, Action<string>? log, CancellationToken ct)
    {
        var session = service.OpenSession(line => WriteLineAsync(stream, line));
        var reader = new BridgeLineReader(stream);
        try
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false) is { } line)
            {
                if (line.TooLong) await service.RejectTooLongAsync(session).ConfigureAwait(false);
                else await service.HandleLineAsync(session, line.Text).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // Gegenseite getrennt, Schreiben hing oder Ratio VPN beendet sich: die Sitzung endet hier.
            log?.Invoke($"Ratio Console: Verbindung beendet ({ex.GetType().Name})");
        }
        finally
        {
            await service.CloseSessionAsync(session).ConfigureAwait(false);
        }
    }

    private static async Task WriteLineAsync(Stream stream, string line)
    {
        var bytes = Encoding.UTF8.GetBytes(line + "\n");
        using var timeout = new CancellationTokenSource(WriteTimeout);
        bool written = false;
        try
        {
            await stream.WriteAsync(bytes, timeout.Token).ConfigureAwait(false);
            await stream.FlushAsync(timeout.Token).ConfigureAwait(false);
            written = true;
        }
        finally
        {
            // Schließen beendet auch das Lesen: Zeilen sollen sich nicht für eine Gegenseite stauen, die nichts mehr abnimmt.
            if (!written) await stream.DisposeAsync().ConfigureAwait(false);
        }
    }
}

/// <summary>Eine gelesene Zeile; bei <see cref="TooLong"/> ist der Text leer.</summary>
internal readonly record struct BridgeLine(string Text, bool TooLong);

/// <summary>
/// Zerlegt einen Datenstrom in Zeilen (\n oder \r\n) mit höchstens <see cref="BridgeProtocol.MaxLineBytes"/> Bytes. Ungültiges
/// UTF-8 wird ersetzt; was dann nicht passt, lehnt die Prüfung des Protokolls ab.
/// </summary>
internal sealed class BridgeLineReader
{
    private const int BufferSize = 4096;
    private const byte NewLine = (byte)'\n';
    private const byte CarriageReturn = (byte)'\r';

    private readonly Stream _stream;
    private readonly byte[] _buffer = new byte[BufferSize];
    private readonly MemoryStream _line = new();
    private int _position;
    private int _length;
    private bool _tooLong;

    public BridgeLineReader(Stream stream) => _stream = stream;

    /// <summary>Nächste Zeile; null am Ende des Datenstroms (eine Zeile ohne Zeilenende zählt nicht).</summary>
    public async Task<BridgeLine?> ReadAsync(CancellationToken ct)
    {
        while (true)
        {
            if (_position == _length)
            {
                _length = await _stream.ReadAsync(_buffer, ct).ConfigureAwait(false);
                _position = 0;
                if (_length == 0) return null;
            }
            int end = Array.IndexOf(_buffer, NewLine, _position, _length - _position);
            int stop = end < 0 ? _length : end;
            Append(_buffer.AsSpan(_position, stop - _position));
            _position = end < 0 ? _length : end + 1;
            if (end >= 0) return TakeLine();
        }
    }

    private void Append(ReadOnlySpan<byte> bytes)
    {
        if (_tooLong) return;
        // Ein Byte Spielraum für ein abschließendes \r; die genaue Grenze prüft TakeLine.
        if (_line.Length + bytes.Length > BridgeProtocol.MaxLineBytes + 1)
        {
            _tooLong = true;
            _line.SetLength(0);
            return;
        }
        _line.Write(bytes);
    }

    private BridgeLine TakeLine()
    {
        var bytes = _line.GetBuffer().AsSpan(0, (int)_line.Length);
        if (bytes.Length > 0 && bytes[^1] == CarriageReturn) bytes = bytes[..^1];
        bool tooLong = _tooLong || bytes.Length > BridgeProtocol.MaxLineBytes;
        var text = tooLong ? "" : Encoding.UTF8.GetString(bytes);
        _line.SetLength(0);
        _tooLong = false;
        return new BridgeLine(text, tooLong);
    }
}
