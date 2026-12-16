using System.Buffers.Binary;
using System.Text;
using RatioVPN.Core.Net;

/// <summary>Tests für „DNS durch den Tunnel“ (eigene Datei, damit Program.cs nicht weiter wächst).</summary>
static partial class DnsTests
{
    public delegate void CheckFn(string name, bool ok, string? detail = null);

    /// <summary>Minimale DNS-Anfrage: ID 0x1234, RD, eine Frage (Typ A, Klasse IN).</summary>
    public static byte[] DnsQ(string name)
    {
        var b = new List<byte> { 0x12, 0x34, 0x01, 0x00, 0, 1, 0, 0, 0, 0, 0, 0 };
        foreach (var label in name.TrimEnd('.').Split('.'))
        {
            var l = Encoding.ASCII.GetBytes(label);
            b.Add((byte)l.Length);
            b.AddRange(l);
        }
        b.Add(0);
        b.AddRange(new byte[] { 0, 1, 0, 1 });
        return b.ToArray();
    }

    /// <summary>Antwort ohne Einträge auf eine Anfrage: gleiche ID und Frage, Antwort-Bit gesetzt.</summary>
    public static byte[] DnsReplyTo(byte[] query)
    {
        var reply = (byte[])query.Clone();
        reply[2] |= 0x80;
        return reply;
    }

    public static void Names(CheckFn Check)
    {
        Console.WriteLine("DNS-Namen:");
        Check("Fragename wird gelesen (klein, ohne Punkt)", DnsQuery.TryReadName(DnsQ("WWW.Example.COM"), out var n) && n == "www.example.com", n);
        Check("Zu kurze Nutzlast → unlesbar", !DnsQuery.TryReadName(new byte[11], out _));
        var q0 = DnsQ("a.b"); q0[5] = 0;
        Check("Keine Frage → unlesbar", !DnsQuery.TryReadName(q0, out _));
        var ptr = new byte[] { 0x12, 0x34, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0xC0, 0x0C, 0, 1, 0, 1 };
        Check("Kompressionszeiger → unlesbar", !DnsQuery.TryReadName(ptr, out _));
        var longLabel = new List<byte> { 0x12, 0x34, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0, 70 };
        longLabel.AddRange(new byte[70]); longLabel.AddRange(new byte[] { 0, 0, 1, 0, 1 });
        Check("Label über 63 Byte → unlesbar", !DnsQuery.TryReadName(longLabel.ToArray(), out _));
        var cut = DnsQ("netflix.com")[..15];
        Check("Mitten im Label abgeschnitten → unlesbar", !DnsQuery.TryReadName(cut, out _));

        var none = Array.Empty<string>();
        string[] local =
        {
            "drucker", "fritz.box", "nas.local", "x.home.arpa", "4.3.168.192.in-addr.arpa", "1.0.20.172.in-addr.arpa",
            "1.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.8.e.f.ip6.arpa",
        };
        var badLocal = local.Where(x => !DnsQuery.IsLocal(x, none)).ToList();
        Check("Lokale Namen und private Rückwärtsanfragen bleiben direkt", badLocal.Count == 0, string.Join(", ", badLocal));
        Check("Adapter-Suffix (mit Schlusspunkt) bleibt direkt", DnsQuery.IsLocal("pc.firma.example", new[] { "firma.example." }));
        Check("Suffix gleich dem Namen bleibt direkt", DnsQuery.IsLocal("Firma.Example", new[] { "firma.example" }));
        string[] remote = { "netflix.com", "1.0.32.172.in-addr.arpa", "8.8.8.8.in-addr.arpa", "notfritz.box.com" };
        var badRemote = remote.Where(x => DnsQuery.IsLocal(x, none)).ToList();
        Check("Öffentliche Namen gehen durch den Tunnel", badRemote.Count == 0, string.Join(", ", badRemote));
        Check("Suffix nur am Ende zählt", !DnsQuery.IsLocal("firma.example.com.evil", new[] { "firma.example" }));
        Check("Wurzel (leerer Name) ist nicht lokal", !DnsQuery.IsLocal("", none));
    }
}
