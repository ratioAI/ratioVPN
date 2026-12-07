using System.Buffers.Binary;

namespace RatioVPN.Core.Dns;

/// <summary>Nutzdaten der DNS-Ereignisse von Windows (Microsoft-Windows-DNS-Client, Ereignis 3006).</summary>
public static class DnsEventPayload
{
    /// <summary>Erstes Feld: der angefragte Name (UTF-16LE, nullterminiert). null = leer, ohne Ende oder zu lang.</summary>
    public static string? ReadQueryName(ReadOnlySpan<byte> userData)
    {
        int chars = 0;
        for (int i = 0; i + 1 < userData.Length; i += 2)
        {
            if (BinaryPrimitives.ReadUInt16LittleEndian(userData[i..]) == 0)
            {
                if (chars == 0 || chars > 255) return null;
                return System.Text.Encoding.Unicode.GetString(userData[..i]);
            }
            chars++;
        }
        return null;
    }
}
