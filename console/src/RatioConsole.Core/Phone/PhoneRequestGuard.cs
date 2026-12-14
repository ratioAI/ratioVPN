using System.Buffers.Text;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace RatioConsole.Core.Phone;

/// <summary>
/// Regeln für Anfragen an die Handy-Tastatur: nur Adressen aus dem Heimnetz, höchstens 20 Anfragen pro Sekunde
/// und Adresse, begrenzte Größen und Sitzungen, die nach 12 Stunden verfallen.
/// </summary>
public sealed class PhoneRequestGuard
{
    public const int MaxTextLength = 2000;
    public const int MaxBodyBytes = 8 * 1024;
    public const int MaxRequestsPerSecond = 20;
    public const int TokenBytes = 16;
    /// <summary>Mehr Handys koppelt niemand; die älteste Sitzung fällt heraus.</summary>
    public const int MaxSessions = 8;
    /// <summary>Längere Cookie-Werte können kein Token sein und werden gar nicht erst verglichen.</summary>
    private const int MaxTokenLength = 64;
    /// <summary>Ab so vielen Adressen werden die ohne aktuelle Anfragen vergessen, damit die Liste nicht wächst.</summary>
    private const int PruneThreshold = 64;
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(12);
    private static readonly TimeSpan RateWindow = TimeSpan.FromSeconds(1);

    private readonly Func<DateTimeOffset> _clock;
    private readonly object _lock = new();
    private readonly Dictionary<IPAddress, Queue<DateTimeOffset>> _recent = new();
    /// <summary>Tokens als ASCII-Bytes ihrer base64url-Form, so wie sie im Cookie stehen.</summary>
    private readonly List<(byte[] Token, DateTimeOffset Expires)> _sessions = [];

    public PhoneRequestGuard(Func<DateTimeOffset>? clock = null) => _clock = clock ?? (() => DateTimeOffset.UtcNow);

    /// <summary>Private, Link-Local- und Loopback-Adressen, auch als IPv4 in IPv6 verpackt.</summary>
    public static bool IsHomeAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            bool isLoopback = bytes[0] == 127;
            bool isLinkLocal = bytes[0] == 169 && bytes[1] == 254;
            return IsLanIpv4(address) || isLoopback || isLinkLocal;
        }
        if (address.AddressFamily != AddressFamily.InterNetworkV6) return false;
        bool isUniqueLocal = (bytes[0] & 0xFE) == 0xFC;
        bool isLinkLocalV6 = bytes[0] == 0xFE && (bytes[1] & 0xC0) == 0x80;
        return IPAddress.IPv6Loopback.Equals(address) || isUniqueLocal || isLinkLocalV6;
    }

    /// <summary>Adresse, unter der Handys im Heimnetz die Konsole erreichen (10/8, 172.16/12, 192.168/16).</summary>
    public static bool IsLanIpv4(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;
        var bytes = address.GetAddressBytes();
        return bytes[0] == 10 || (bytes[0] == 172 && (bytes[1] & 0xF0) == 16) || (bytes[0] == 192 && bytes[1] == 168);
    }

    public static bool IsTextAllowed(string? text) => !string.IsNullOrEmpty(text) && text.Length <= MaxTextLength;

    /// <summary>Gleitendes Fenster je Adresse; abgewiesene Anfragen zählen nicht mit.</summary>
    public bool TryAcquire(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var now = _clock();
        lock (_lock)
        {
            if (_recent.Count > PruneThreshold) Prune(now);
            if (!_recent.TryGetValue(address, out var times)) _recent[address] = times = new Queue<DateTimeOffset>();
            while (times.Count > 0 && now - times.Peek() >= RateWindow) times.Dequeue();
            if (times.Count >= MaxRequestsPerSecond) return false;
            times.Enqueue(now);
            return true;
        }
    }

    /// <summary>Neues Sitzungs-Token: 128 Bit Zufall, base64url ohne Auffüllung.</summary>
    public string CreateSession()
    {
        string token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TokenBytes));
        lock (_lock)
        {
            RemoveExpiredSessions();
            if (_sessions.Count >= MaxSessions) _sessions.RemoveAt(0);
            _sessions.Add((Encoding.ASCII.GetBytes(token), _clock() + SessionLifetime));
        }
        return token;
    }

    /// <summary>Vergleicht in konstanter Zeit, damit die Antwortzeit nichts über das Token verrät.</summary>
    public bool IsValidSession(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > MaxTokenLength) return false;
        var candidate = Encoding.ASCII.GetBytes(token);
        lock (_lock)
        {
            RemoveExpiredSessions();
            bool found = false;
            foreach (var session in _sessions) found |= CryptographicOperations.FixedTimeEquals(candidate, session.Token);
            return found;
        }
    }

    public void RevokeAll()
    {
        lock (_lock) _sessions.Clear();
    }

    private void RemoveExpiredSessions()
    {
        var now = _clock();
        _sessions.RemoveAll(s => now >= s.Expires);
    }

    private void Prune(DateTimeOffset now)
    {
        foreach (var key in _recent.Where(p => p.Value.Count == 0 || now - p.Value.Last() >= RateWindow).Select(p => p.Key).ToList())
            _recent.Remove(key);
    }
}
