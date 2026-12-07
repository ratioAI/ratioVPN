using System.Buffers.Binary;
using System.Text;

namespace RatioVPN.Core.Net;

/// <summary>
/// Liest den Fragenamen aus einer DNS-Anfrage und erkennt Namen, die im lokalen Netz bleiben müssen
/// (Router, Drucker, Firmennetz). Kein vollständiger DNS-Parser.
/// </summary>
public static class DnsQuery
{
    private static readonly string[] LocalEndings =
        { "local", "lan", "home", "home.arpa", "internal", "intranet", "corp", "fritz.box", "box" };

    private static readonly string[] PrivateReverse = BuildPrivateReverse();

    private static string[] BuildPrivateReverse()
    {
        var l = new List<string> { "10.in-addr.arpa", "168.192.in-addr.arpa", "254.169.in-addr.arpa" };
        for (int i = 16; i <= 31; i++) l.Add($"{i}.172.in-addr.arpa");
        // fe80::/10 und fc00::/7 (Nibbles rückwärts)
        l.AddRange(new[] { "8.e.f.ip6.arpa", "9.e.f.ip6.arpa", "a.e.f.ip6.arpa", "b.e.f.ip6.arpa", "c.f.ip6.arpa", "d.f.ip6.arpa" });
        return l.ToArray();
    }

    /// <summary>Erste Frage als kleingeschriebener Name ohne Schlusspunkt; false, wenn sie sich nicht sicher lesen lässt.</summary>
    public static bool TryReadName(ReadOnlySpan<byte> dns, out string name)
    {
        name = "";
        if (dns.Length < 12) return false;
        if (BinaryPrimitives.ReadUInt16BigEndian(dns[4..]) == 0) return false;
        var sb = new StringBuilder();
        int i = 12;
        while (true)
        {
            if (i >= dns.Length) return false;
            int len = dns[i];
            if (len == 0) break;
            if ((len & 0xC0) != 0 || len > 63) return false;
            if (i + 1 + len > dns.Length) return false;
            if (sb.Length > 0) sb.Append('.');
            sb.Append(Encoding.ASCII.GetString(dns.Slice(i + 1, len)));
            if (sb.Length > 253) return false;
            i += 1 + len;
        }
        name = sb.ToString().ToLowerInvariant();
        return true;
    }

    /// <summary>Muss direkt (am VPN vorbei) aufgelöst werden: einteilige und lokale Namen, private Rückwärtsanfragen, eigene Suffixe.</summary>
    public static bool IsLocal(string name, IReadOnlyCollection<string> directSuffixes)
    {
        var n = name.TrimEnd('.').ToLowerInvariant();
        if (n.Length == 0) return false;
        if (!n.Contains('.')) return true;
        foreach (var e in LocalEndings) if (Matches(n, e)) return true;
        foreach (var e in PrivateReverse) if (Matches(n, e)) return true;
        foreach (var raw in directSuffixes)
        {
            var s = raw.Trim().TrimEnd('.').ToLowerInvariant();
            if (s.Length > 0 && Matches(n, s)) return true;
        }
        return false;
    }

    private static bool Matches(string name, string suffix) =>
        name == suffix || name.EndsWith("." + suffix, StringComparison.Ordinal);
}
