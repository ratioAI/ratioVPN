namespace RatioVPN.Core.Update;

/// <summary>Ergebnis der Authenticode-Prüfung einer Datei.</summary>
public sealed record SignerInfo(bool Signed, bool Valid, string Subject)
{
    public static readonly SignerInfo Unsigned = new(false, false, "");
}

public static class SignaturePolicy
{
    /// <summary>
    /// Ist die laufende exe gültig signiert, muss der Installer gültig und vom selben Herausgeber signiert sein.
    /// Unsignierte Builds (bis zur SignPath-Zusage) verlassen sich auf die Signatur von latest.json und den SHA-256.
    /// </summary>
    public static bool Accepts(SignerInfo running, SignerInfo installer)
    {
        if (!running.Signed || !running.Valid) return true;
        return installer.Signed && installer.Valid
               && running.Subject.Length > 0
               && string.Equals(running.Subject, installer.Subject, StringComparison.OrdinalIgnoreCase);
    }
}
