using System.Security.Cryptography;

namespace RatioVPN.Core.Update;

/// <summary>Signatur über die exakten Bytes von latest.json: ECDSA P-256 mit SHA-256, Signatur als Base64 (r‖s, 64 Byte).</summary>
public static class UpdateSigner
{
    /// <summary>Neues Schlüsselpaar: privat als PKCS#8, öffentlich als SubjectPublicKeyInfo (beides Base64).</summary>
    public static (string PrivateKey, string PublicKey) GenerateKeyPair()
    {
        using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (Convert.ToBase64String(ec.ExportPkcs8PrivateKey()), Convert.ToBase64String(ec.ExportSubjectPublicKeyInfo()));
    }

    public static string PublicKeyOf(string privateKey)
    {
        using var ec = ECDsa.Create();
        ec.ImportPkcs8PrivateKey(Convert.FromBase64String(privateKey.Trim()), out _);
        return Convert.ToBase64String(ec.ExportSubjectPublicKeyInfo());
    }

    public static string Sign(ReadOnlySpan<byte> data, string privateKey)
    {
        using var ec = ECDsa.Create();
        ec.ImportPkcs8PrivateKey(Convert.FromBase64String(privateKey.Trim()), out _);
        if (ec.KeySize != 256) throw new CryptographicException("Erwartet wird ein P-256-Schlüssel.");
        return Convert.ToBase64String(ec.SignData(data, HashAlgorithmName.SHA256));
    }

    /// <summary>true nur bei gültiger Signatur. Jede Unstimmigkeit (Format, Schlüssel, Länge) ergibt false, nie eine Ausnahme.</summary>
    public static bool Verify(ReadOnlySpan<byte> data, string? signature, string? publicKey)
    {
        if (string.IsNullOrWhiteSpace(signature) || string.IsNullOrWhiteSpace(publicKey)) return false;
        try
        {
            var sig = Convert.FromBase64String(signature.Trim());
            if (sig.Length != 64) return false;
            using var ec = ECDsa.Create();
            ec.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey.Trim()), out _);
            if (ec.KeySize != 256) return false;
            return ec.VerifyData(data, sig, HashAlgorithmName.SHA256);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException)
        {
            return false;
        }
    }
}
