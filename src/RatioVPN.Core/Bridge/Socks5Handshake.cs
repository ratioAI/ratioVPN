using System.Buffers.Binary;
using System.Net;
using System.Text;

namespace RatioVPN.Core.Bridge;

/// <summary>Antwortcodes nach RFC 1928, Abschnitt 6.</summary>
public enum Socks5Reply : byte
{
    Succeeded = 0x00,
    GeneralFailure = 0x01,
    NotAllowed = 0x02,
    NetworkUnreachable = 0x03,
    HostUnreachable = 0x04,
    ConnectionRefused = 0x05,
    TtlExpired = 0x06,
    CommandNotSupported = 0x07,
    AddressTypeNotSupported = 0x08,
}

public enum Socks5ParseStatus
{
    /// <summary>Die Nachricht ist noch nicht vollständig angekommen.</summary>
    NeedMore,
    Ok,
    /// <summary>Ungültig: Verbindung schließen (bei einer Anfrage vorher mit dem gelieferten Code antworten).</summary>
    Invalid,
}

/// <summary>Ziel einer CONNECT-Anfrage: entweder eine IPv4-Adresse oder ein Hostname.</summary>
public sealed record Socks5Request(IPAddress? Address, string? Host, ushort Port);

/// <summary>
/// Lesen und Schreiben der SOCKS5-Nachrichten (RFC 1928) ohne Netzwerkzugriff. Unterstützt nur, was Chromium braucht:
/// ohne Anmeldung, nur CONNECT, IPv4-Adressen und Hostnamen.
/// </summary>
public static class Socks5Handshake
{
    public const byte Version = 5;
    public const byte MethodNoAuth = 0x00;
    public const byte MethodNoAcceptable = 0xFF;
    public const byte CommandConnect = 0x01;
    public const byte AddressIPv4 = 0x01;
    public const byte AddressDomain = 0x03;
    public const int MaxDomainLength = 255;

    private const int HeaderLength = 4;
    private const int PortLength = 2;
    private const int IPv4Length = 4;

    /// <summary>Begrüßung (VER, NMETHODS, METHODS): gewählte Methode ist „ohne Anmeldung“ oder „keine passende“.</summary>
    public static Socks5ParseStatus ParseGreeting(ReadOnlySpan<byte> data, out int consumed, out byte method)
    {
        consumed = 0;
        method = MethodNoAcceptable;
        if (data.Length < 2) return data.Length == 1 && data[0] != Version ? Socks5ParseStatus.Invalid : Socks5ParseStatus.NeedMore;
        if (data[0] != Version) return Socks5ParseStatus.Invalid;
        int count = data[1];
        if (data.Length < 2 + count) return Socks5ParseStatus.NeedMore;
        if (data.Slice(2, count).Contains(MethodNoAuth)) method = MethodNoAuth;
        consumed = 2 + count;
        return Socks5ParseStatus.Ok;
    }

    /// <summary>Anfrage (VER, CMD, RSV, ATYP, DST.ADDR, DST.PORT). Bei Invalid steht in reply die passende Antwort.</summary>
    public static Socks5ParseStatus ParseRequest(ReadOnlySpan<byte> data, out int consumed, out Socks5Request? request, out Socks5Reply reply)
    {
        consumed = 0;
        request = null;
        reply = Socks5Reply.GeneralFailure;
        if (data.Length < HeaderLength) return data.Length > 0 && data[0] != Version ? Socks5ParseStatus.Invalid : Socks5ParseStatus.NeedMore;
        if (data[0] != Version || data[2] != 0) return Socks5ParseStatus.Invalid;
        if (data[1] != CommandConnect)
        {
            reply = Socks5Reply.CommandNotSupported;
            return Socks5ParseStatus.Invalid;
        }
        return data[3] switch
        {
            AddressIPv4 => ParseIPv4(data, out consumed, out request, out reply),
            AddressDomain => ParseDomain(data, out consumed, out request, out reply),
            // IPv6-Ziele (Typ 4) lehnt der Proxy ab: Ratio VPN blockt IPv6 für umgeleitete Programme ohnehin.
            _ => Unsupported(out reply),
        };
    }

    private static Socks5ParseStatus Unsupported(out Socks5Reply reply)
    {
        reply = Socks5Reply.AddressTypeNotSupported;
        return Socks5ParseStatus.Invalid;
    }

    private static Socks5ParseStatus ParseIPv4(ReadOnlySpan<byte> data, out int consumed, out Socks5Request? request, out Socks5Reply reply)
    {
        consumed = 0;
        request = null;
        reply = Socks5Reply.GeneralFailure;
        int length = HeaderLength + IPv4Length + PortLength;
        if (data.Length < length) return Socks5ParseStatus.NeedMore;
        ushort port = BinaryPrimitives.ReadUInt16BigEndian(data[(HeaderLength + IPv4Length)..]);
        if (port == 0) return Socks5ParseStatus.Invalid;
        request = new Socks5Request(new IPAddress(data.Slice(HeaderLength, IPv4Length)), null, port);
        consumed = length;
        return Socks5ParseStatus.Ok;
    }

    private static Socks5ParseStatus ParseDomain(ReadOnlySpan<byte> data, out int consumed, out Socks5Request? request, out Socks5Reply reply)
    {
        consumed = 0;
        request = null;
        reply = Socks5Reply.GeneralFailure;
        if (data.Length < HeaderLength + 1) return Socks5ParseStatus.NeedMore;
        int nameLength = data[HeaderLength];
        if (nameLength == 0) return Socks5ParseStatus.Invalid;
        int length = HeaderLength + 1 + nameLength + PortLength;
        if (data.Length < length) return Socks5ParseStatus.NeedMore;
        var name = data.Slice(HeaderLength + 1, nameLength);
        foreach (var b in name)
            if (!IsHostChar(b)) return Socks5ParseStatus.Invalid;
        ushort port = BinaryPrimitives.ReadUInt16BigEndian(data[(HeaderLength + 1 + nameLength)..]);
        if (port == 0) return Socks5ParseStatus.Invalid;
        request = new Socks5Request(null, Encoding.ASCII.GetString(name), port);
        consumed = length;
        return Socks5ParseStatus.Ok;
    }

    /// <summary>Chromium schickt Hostnamen in ASCII (internationale Namen als Punycode); alles andere ist kein gültiger Name.</summary>
    private static bool IsHostChar(byte b) =>
        b is (>= (byte)'a' and <= (byte)'z') or (>= (byte)'A' and <= (byte)'Z') or (>= (byte)'0' and <= (byte)'9')
            or (byte)'-' or (byte)'.' or (byte)'_';

    public static byte[] MethodReply(byte method) => new[] { Version, method };

    /// <summary>Antwort auf die Anfrage. BND.ADDR/BND.PORT bleiben 0.0.0.0:0, Chromium wertet sie nicht aus.</summary>
    public static byte[] BuildReply(Socks5Reply code) => new byte[] { Version, (byte)code, 0, AddressIPv4, 0, 0, 0, 0, 0, 0 };
}
