using System.Text.Json;

namespace RatioVPN.Core.Settings;

/// <summary>Kopiert Einstellungen zwischen Benutzerprofil und Maschine; die Schlüssel jeder Verbindung werden dabei neu verschlüsselt.</summary>
public static class SettingsTransfer
{
    /// <summary>
    /// Unabhängige Kopie mit neu geschützten Verbindungen. Eine Verbindung, die sich nicht entschlüsseln lässt (z. B. Schlüssel
    /// eines anderen Windows-Kontos), bleibt unverändert und steht in <paramref name="skipped"/>: zurückkopiert passt sie wieder.
    /// </summary>
    public static AppSettings Copy(AppSettings source, ISecretProtector from, ISecretProtector to, out List<string> skipped)
    {
        var copy = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(source))!;
        skipped = new List<string>();
        foreach (var tunnel in copy.Tunnels)
        {
            try
            {
                tunnel.ProtectedConfig = to.Protect(from.Unprotect(tunnel.ProtectedConfig));
            }
            catch (Exception ex)
            {
                // DPAPI und Base64 werfen je nach Ursache verschiedene Fehler; der Aufrufer meldet die Verbindung samt Grund.
                skipped.Add($"{tunnel.Name}: {ex.Message}");
            }
        }
        return copy;
    }
}
