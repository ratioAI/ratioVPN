using System.Collections.Concurrent;
using RatioVPN.Core.WireGuard;

namespace RatioVPN.Core.Routing;

/// <summary>
/// Tabelle der durch einen Tunnel weitergeleiteten DNS-Anfragen (UDP): merkt sich die ursprüngliche Anfrage, damit die
/// Antwort in deren Adressfamilie und an deren Absender zurückgeht, und zählt unbeantwortete Anfragen pro Tunnel.
/// </summary>
internal sealed class DnsForwarder
{
    /// <summary>Ohne Antwort nach dieser Zeit zählt eine Anfrage als unbeantwortet.</summary>
    public const long UnansweredAfterMs = 3_000;
    /// <summary>Danach wird der Eintrag verworfen (späte Antworten werden ignoriert).</summary>
    public const long ExpireAfterMs = 10_000;

    internal sealed class Pending
    {
        public required byte[] Request;
        public required uint Server;
        public required uint IfIdx;
        public required uint SubIfIdx;
        public required long SentAt;
        /// <summary>ID der DNS-Anfrage; nur eine Antwort mit derselben ID gehört zu ihr.</summary>
        public required ushort QueryId;
        public bool Counted;
    }

    private readonly ConcurrentDictionary<(WgTunnel Tunnel, ushort Port), Pending> _pending = new();
    private readonly ConcurrentDictionary<string, int> _streak = new();
    private long _forwarded;

    public long Forwarded => Interlocked.Read(ref _forwarded);

    public void CountForwarded() => Interlocked.Increment(ref _forwarded);

    /// <summary>Freien Port im dynamischen Bereich belegen; false, wenn keiner frei ist.</summary>
    public bool TryAdd(WgTunnel tunnel, Func<ushort, bool> portUsedElsewhere, Pending entry, out ushort port)
    {
        for (int i = 0; i < 64; i++)
        {
            port = (ushort)Random.Shared.Next(49152, 65536);
            if (portUsedElsewhere(port)) continue;
            if (_pending.TryAdd((tunnel, port), entry)) return true;
        }
        port = 0;
        return false;
    }

    /// <summary>
    /// Antwort zu einer offenen Anfrage (gleicher Server, gleiche ID): Eintrag entnehmen und Zähler des Tunnels zurücksetzen.
    /// Bei fremder ID bleibt die Anfrage offen, denn der Port kann zugleich einem Socket mit Port-Regel gehören.
    /// </summary>
    public bool TryTakeReply(WgTunnel tunnel, ushort port, uint fromAddr, ushort replyId, long now, out Pending entry)
    {
        if (_pending.TryGetValue((tunnel, port), out entry!) && entry.Server == fromAddr && entry.QueryId == replyId
            && now - entry.SentAt <= ExpireAfterMs && _pending.TryRemove((tunnel, port), out entry!))
        {
            _streak[tunnel.Id] = 0;
            return true;
        }
        entry = null!;
        return false;
    }

    public bool IsPending(WgTunnel tunnel, ushort port) => _pending.ContainsKey((tunnel, port));

    /// <summary>Abgelaufene Anfragen auswerten (jede zählt einmal) und alte Einträge entfernen.</summary>
    public void Sweep(long now)
    {
        foreach (var kv in _pending)
        {
            var p = kv.Value;
            long age = now - p.SentAt;
            if (age > UnansweredAfterMs && !p.Counted)
            {
                p.Counted = true;
                _streak.AddOrUpdate(kv.Key.Tunnel.Id, 1, (_, n) => n + 1);
            }
            if (age > ExpireAfterMs) _pending.TryRemove(kv.Key, out _);
        }
    }

    public int Streak(string tunnelId, long now)
    {
        Sweep(now);
        return _streak.GetValueOrDefault(tunnelId);
    }

    public void Reset(string tunnelId) => _streak.TryRemove(tunnelId, out _);

    public void RemoveTunnel(string tunnelId)
    {
        foreach (var k in _pending.Keys.Where(k => k.Tunnel.Id == tunnelId).ToList()) _pending.TryRemove(k, out _);
        _streak.TryRemove(tunnelId, out _);
    }
}
