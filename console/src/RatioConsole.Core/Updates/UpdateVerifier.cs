using System.Security.Cryptography;
using System.Text;

namespace RatioConsole.Core.Updates;

/// <summary>
/// Prüft Updates: Signatur von console-latest.json (ECDSA P-256 mit SHA-256 über die exakten Bytes, Signatur als
/// Base64 von r‖s), SHA-256 des Pakets und die Download-Adressen. Jede Unstimmigkeit ergibt false, nie eine Ausnahme.
/// </summary>
public sealed class UpdateVerifier
{
    /// <summary>
    /// Öffentlicher Update-Schlüssel von Ratio VPN (src/RatioVPN.Core/Update/UpdateKey.cs). Konsole und Ratio VPN haben
    /// denselben Herausgeber, deshalb signiert ein Schlüssel beide; ändert er sich dort, muss er hier mit.
    /// </summary>
    public const string RatioPublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAENVLDpTVDHE/eoJfmFD4fGZhdZ637wGbQ89bwlCTdohvmY7z9CegkeneqxOYc3zLHEdTioh8TcIhGYQv3t6yOmQ==";

    private const int SignatureLength = 64;
    private const int KeySizeBits = 256;
    private const int Sha256HexLength = 64;

    /// <summary>GitHub liefert Release-Dateien von github.com aus und leitet auf diese Speicher-Hosts weiter.</summary>
    private static readonly HashSet<string> AllowedHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com",
    };

    private readonly string _publicKey;

    /// <param name="publicKey">SubjectPublicKeyInfo als Base64; Tests geben einen eigenen Schlüssel an.</param>
    public UpdateVerifier(string publicKey = RatioPublicKey) => _publicKey = publicKey;

    public bool IsSignatureValid(ReadOnlySpan<byte> manifest, string? signature)
    {
        if (string.IsNullOrWhiteSpace(signature) || string.IsNullOrWhiteSpace(_publicKey)) return false;
        try
        {
            var bytes = Convert.FromBase64String(signature.Trim());
            if (bytes.Length != SignatureLength) return false;
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(_publicKey.Trim()), out _);
            return key.KeySize == KeySizeBits && key.VerifyData(manifest, bytes, HashAlgorithmName.SHA256);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException)
        {
            // Kaputte Signatur oder kaputter Schlüssel heißt schlicht: nicht signiert.
            return false;
        }
    }

    /// <summary>Vergleicht den SHA-256 des Inhalts in fester Zeit mit dem Wert aus dem Manifest.</summary>
    public static bool MatchesHash(Stream content, string? expectedSha256)
    {
        if (expectedSha256 is not { Length: Sha256HexLength } || !expectedSha256.All(char.IsAsciiHexDigit)) return false;
        var actual = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(actual), Encoding.ASCII.GetBytes(expectedSha256.ToLowerInvariant()));
    }

    /// <summary>Nur https zu den GitHub-Hosts für Release-Dateien, ohne Anmeldedaten und fremden Port.</summary>
    public static bool IsAllowedDownload(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && IsAllowedDownload(uri);

    public static bool IsAllowedDownload(Uri uri) =>
        uri.IsAbsoluteUri
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.IsDefaultPort
        && uri.UserInfo.Length == 0
        && AllowedHosts.Contains(uri.IdnHost);
}
