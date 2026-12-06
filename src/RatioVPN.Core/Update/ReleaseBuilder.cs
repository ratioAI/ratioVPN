using System.Security.Cryptography;

namespace RatioVPN.Core.Update;

/// <summary>Erzeugt latest.json und latest.json.sig für ein Release (vom ReleaseTool im Release-Workflow benutzt).</summary>
public static class ReleaseBuilder
{
    /// <summary>
    /// Schreibt beide Dateien neben den Installer. Bricht ab, wenn der private Schlüssel nicht zum öffentlichen
    /// Schlüssel passt, den die App eingebaut hat – sonst entstünde ein Release, das keine App annimmt.
    /// </summary>
    public static UpdateManifest Write(string installerPath, SemVer version, string notesDe, string notesEn, SemVer minVersion,
        string privateKey, string expectedPublicKey)
    {
        if (!File.Exists(installerPath)) throw new FileNotFoundException("Installer nicht gefunden.", installerPath);
        var name = Path.GetFileName(installerPath);
        if (!UpdateManifest.IsSafeFileName(name)) throw new FormatException($"Installer-Name '{name}' ist nicht erlaubt (nur Buchstaben, Ziffern, . - _ und .exe).");
        if (string.IsNullOrWhiteSpace(expectedPublicKey)) throw new InvalidOperationException("In UpdateKey.PublicKey ist noch kein öffentlicher Schlüssel eingetragen.");
        if (UpdateSigner.PublicKeyOf(privateKey) != expectedPublicKey.Trim())
            throw new CryptographicException("Der private Schlüssel passt nicht zum öffentlichen Schlüssel in der App (UpdateKey.PublicKey).");

        string sha;
        using (var fs = File.OpenRead(installerPath)) sha = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
        var manifest = new UpdateManifest(version, name, sha, notesDe, notesEn, minVersion);
        var bytes = manifest.ToUtf8();
        var signature = UpdateSigner.Sign(bytes, privateKey);
        if (!UpdateSigner.Verify(bytes, signature, expectedPublicKey)) throw new CryptographicException("Signatur ließ sich nicht prüfen.");
        var dir = Path.GetDirectoryName(Path.GetFullPath(installerPath))!;
        File.WriteAllBytes(Path.Combine(dir, UpdateManifest.FileName), bytes);
        File.WriteAllText(Path.Combine(dir, UpdateManifest.SignatureFileName), signature + "\n");
        return manifest;
    }
}
