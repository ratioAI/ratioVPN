namespace RatioVPN.Core.Update;

/// <summary>
/// Öffentlicher Schlüssel (ECDSA P-256, SubjectPublicKeyInfo, Base64), mit dem die App latest.json prüft.
/// Leer = Updates noch nicht eingerichtet. Wird von „RatioVPN.ReleaseTool keygen“ eingetragen (siehe docs/RELEASE.md).
/// </summary>
public static class UpdateKey
{
    public const string PublicKey = "";
}
