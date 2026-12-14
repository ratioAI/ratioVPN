using System.Security.Cryptography;
using System.Text;
using RatioConsole.Core.Updates;

namespace RatioConsole.Tests.Updates;

public sealed class UpdateVerifierTests : IDisposable
{
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly byte[] _manifest = ConsoleUpdateManifestTests.Json();

    public void Dispose() => _key.Dispose();

    private string PublicKey => Convert.ToBase64String(_key.ExportSubjectPublicKeyInfo());

    private string Sign(byte[] data) => Convert.ToBase64String(_key.SignData(data, HashAlgorithmName.SHA256));

    [Fact]
    public void Verifier_AcceptsValidSignature()
    {
        var verifier = new UpdateVerifier(PublicKey);

        Assert.True(verifier.IsSignatureValid(_manifest, Sign(_manifest)));
        Assert.True(verifier.IsSignatureValid(_manifest, Sign(_manifest) + "\n"));
    }

    [Fact]
    public void Verifier_RejectsBadSignature()
    {
        var verifier = new UpdateVerifier(PublicKey);
        var signature = Sign(_manifest);
        var changed = (byte[])_manifest.Clone();
        changed[^3] ^= 1;
        var der = Convert.ToBase64String(_key.SignData(_manifest, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));

        Assert.False(verifier.IsSignatureValid(changed, signature));
        Assert.False(verifier.IsSignatureValid(_manifest, der));
        Assert.False(verifier.IsSignatureValid(_manifest, null));
        Assert.False(verifier.IsSignatureValid(_manifest, ""));
        Assert.False(verifier.IsSignatureValid(_manifest, "kein base64!"));
        Assert.False(verifier.IsSignatureValid(_manifest, Convert.ToBase64String(new byte[64])));
        // Der eingebaute Schlüssel von Ratio VPN kennt den Testschlüssel nicht.
        Assert.False(new UpdateVerifier().IsSignatureValid(_manifest, signature));
    }

    [Theory]
    [InlineData("")]
    [InlineData("kein base64!")]
    [InlineData("AAAA")]
    public void Verifier_RejectsBrokenPublicKey(string publicKey)
    {
        Assert.False(new UpdateVerifier(publicKey).IsSignatureValid(_manifest, Sign(_manifest)));
    }

    [Fact]
    public void Verifier_RejectsHashMismatch()
    {
        var zip = Encoding.UTF8.GetBytes("Inhalt des Pakets");
        var hash = Convert.ToHexString(SHA256.HashData(zip));

        Assert.True(UpdateVerifier.MatchesHash(new MemoryStream(zip), hash));
        Assert.True(UpdateVerifier.MatchesHash(new MemoryStream(zip), hash.ToLowerInvariant()));
        Assert.False(UpdateVerifier.MatchesHash(new MemoryStream(Encoding.UTF8.GetBytes("anderer Inhalt")), hash));
        Assert.False(UpdateVerifier.MatchesHash(new MemoryStream(zip), hash[..^1]));
        Assert.False(UpdateVerifier.MatchesHash(new MemoryStream(zip), null));
        Assert.False(UpdateVerifier.MatchesHash(new MemoryStream(zip), new string('z', 64)));
    }

    [Theory]
    [InlineData("http://github.com/ratioAI/ratioVPN/releases/download/console-v0.2.0/RatioConsole-win-x64.zip")]
    [InlineData("https://example.com/RatioConsole-win-x64.zip")]
    [InlineData("https://github.com.example.com/RatioConsole-win-x64.zip")]
    [InlineData("https://raw.githubusercontent.com/ratioAI/ratioVPN/main/x.zip")]
    [InlineData("https://user:pass@github.com/ratioAI/ratioVPN/releases/download/x.zip")]
    [InlineData("https://github.com:8443/ratioAI/ratioVPN/releases/download/x.zip")]
    [InlineData("file:///C:/RatioConsole-win-x64.zip")]
    [InlineData("/releases/download/x.zip")]
    [InlineData("")]
    [InlineData(null)]
    public void Verifier_RejectsForeignHost(string? url)
    {
        Assert.False(UpdateVerifier.IsAllowedDownload(url));
    }

    [Theory]
    [InlineData("https://github.com/ratioAI/ratioVPN/releases/download/console-v0.2.0/RatioConsole-win-x64.zip")]
    [InlineData("https://objects.githubusercontent.com/github-production-release-asset-2e65be/1/2?X-Amz-Signature=abc")]
    [InlineData("https://release-assets.githubusercontent.com/github-production-release-asset/1/2?sp=r")]
    public void Verifier_AcceptsGitHubDownloads(string url)
    {
        Assert.True(UpdateVerifier.IsAllowedDownload(url));
    }
}
