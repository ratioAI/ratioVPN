using System.Buffers.Binary;
using System.Net;
using System.Text;
using RatioVPN.Core.Net;

static partial class DnsTests
{
    public static uint Ip(string s) => IpPacket.ParseV4(IPAddress.Parse(s));

    /// <summary>IPv6-UDP-Paket für Tests (Prüfsumme egal – der Weg nach draußen prüft sie nicht).</summary>
    public static byte[] UdpV6(string src, ushort sp, string dst, ushort dp, byte[] payload)
    {
        var p = new byte[48 + payload.Length];
        p[0] = 0x60;
        BinaryPrimitives.WriteUInt16BigEndian(p.AsSpan(4), (ushort)(8 + payload.Length));
        p[6] = IpProto.Udp; p[7] = 64;
        IPAddress.Parse(src).GetAddressBytes().CopyTo(p, 8);
        IPAddress.Parse(dst).GetAddressBytes().CopyTo(p, 24);
        BinaryPrimitives.WriteUInt16BigEndian(p.AsSpan(40), sp);
        BinaryPrimitives.WriteUInt16BigEndian(p.AsSpan(42), dp);
        BinaryPrimitives.WriteUInt16BigEndian(p.AsSpan(44), (ushort)(8 + payload.Length));
        payload.CopyTo(p, 48);
        return p;
    }

    public static void Packets(CheckFn Check)
    {
        Console.WriteLine("UDP-Pakete bauen:");
        var abc = Encoding.ASCII.GetBytes("abc");
        var p = IpPacket.BuildUdpV4(Ip("10.2.0.2"), Ip("10.2.0.1"), 50000, 53, abc);
        bool ok = IpPacket.TryParse(p, out var i) && i.Version == 4 && i.Protocol == IpProto.Udp && i.SrcPort == 50000 && i.DstPort == 53
                  && i.SrcV4 == Ip("10.2.0.2") && i.DstV4 == Ip("10.2.0.1") && IpPacket.VerifyChecksumsV4(p) && Encoding.ASCII.GetString(p, 28, p.Length - 28) == "abc";
        Check("IPv4-UDP-Paket mit gültigen Prüfsummen", ok);

        var req = IpPacket.BuildUdpV4(Ip("192.168.1.50"), Ip("192.168.1.1"), 51000, 53, abc);
        var rep = IpPacket.BuildUdpReply(req, Encoding.ASCII.GetBytes("xyz"));
        ok = IpPacket.TryParse(rep, out i) && i.Version == 4 && i.SrcV4 == Ip("192.168.1.1") && i.SrcPort == 53 && i.DstV4 == Ip("192.168.1.50")
             && i.DstPort == 51000 && IpPacket.VerifyChecksumsV4(rep) && Encoding.ASCII.GetString(rep, 28, rep.Length - 28) == "xyz";
        Check("Antwort auf IPv4-Anfrage vertauscht Adressen und Ports", ok);

        var req6 = UdpV6("fe80::1", 51001, "fe80::2", 53, abc);
        var rep6 = IpPacket.BuildUdpReply(req6, Encoding.ASCII.GetBytes("xyz"));
        ok = rep6[0] == 0x60 && rep6[6] == IpProto.Udp && new IPAddress(rep6.AsSpan(8, 16)).Equals(IPAddress.Parse("fe80::2"))
             && new IPAddress(rep6.AsSpan(24, 16)).Equals(IPAddress.Parse("fe80::1"))
             && BinaryPrimitives.ReadUInt16BigEndian(rep6.AsSpan(40)) == 53 && BinaryPrimitives.ReadUInt16BigEndian(rep6.AsSpan(42)) == 51001
             && IpPacket.VerifyUdpChecksumV6(rep6) && Encoding.ASCII.GetString(rep6, 48, rep6.Length - 48) == "xyz";
        Check("Antwort auf IPv6-Anfrage kommt als IPv6 mit gültiger Prüfsumme", ok);
        var bad = (byte[])rep6.Clone(); bad[50] ^= 0xFF;
        Check("Kaputte IPv6-Prüfsumme wird erkannt", !IpPacket.VerifyUdpChecksumV6(bad));
    }
}
