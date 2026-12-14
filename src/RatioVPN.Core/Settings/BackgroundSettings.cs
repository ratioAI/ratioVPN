namespace RatioVPN.Core.Settings;

/// <summary>
/// Einstellungen beim Einrichten und Entfernen des Hintergrundmodus. Solange er eingerichtet ist, speichern Oberfläche und
/// Hintergrund nur maschinenweit; das Benutzerprofil bleibt auf dem Stand der ersten Einrichtung.
/// </summary>
public static class BackgroundSettings
{
    private const string BackupInfix = ".vorher-";

    /// <param name="Kept">Schon eingerichtet: die Maschinen-Einstellungen blieben, nur „Ratio Console erlauben“ ist jetzt an.</param>
    /// <param name="Marker">Was nach dem Anlegen der Aufgabe in die Markierungsdatei gehört.</param>
    /// <param name="BackupPath">Wohin ersetzte Maschinen-Einstellungen gesichert wurden, sonst null.</param>
    public sealed record InstallResult(AppSettings Settings, bool Kept, BackgroundMarker Marker, IReadOnlyList<string> Skipped, string? BackupPath);

    /// <summary>
    /// Beim ersten Einrichten die Einstellungen des Benutzers übernehmen (Schlüssel neu für die Maschine). Bei einer Wiederholung
    /// bleiben die Maschinen-Einstellungen, denn nur dort steht, was seitdem geändert wurde. Schaltet Ratio Console ein und speichert.
    /// </summary>
    /// <param name="marker">Markierung im abgesicherten Maschinenordner, null beim ersten Einrichten.</param>
    public static InstallResult Install(SettingsStore user, SettingsStore machine, BackgroundMarker? marker,
        ISecretProtector userProtector, ISecretProtector machineProtector, DateTime now)
    {
        if (marker != null && File.Exists(machine.FilePath))
        {
            var kept = machine.Load();
            kept.ConsoleBridgeEnabled = true;
            machine.Save(kept);
            return new InstallResult(kept, Kept: true, marker, Array.Empty<string>(), BackupPath: null);
        }
        var source = user.Load();
        var backup = BackUp(machine.FilePath, now);
        var copy = SettingsTransfer.Copy(source, userProtector, machineProtector, out var skipped);
        copy.ConsoleBridgeEnabled = true;
        machine.Save(copy);
        return new InstallResult(copy, Kept: false, marker ?? new BackgroundMarker(now, source.ConsoleBridgeEnabled), skipped, backup);
    }

    /// <summary>Entfernen: Einstellungen zurück ins Benutzerprofil, „Ratio Console erlauben“ wie vor der Einrichtung.</summary>
    public static AppSettings Remove(SettingsStore machine, SettingsStore user, BackgroundMarker? marker,
        ISecretProtector machineProtector, ISecretProtector userProtector, out List<string> skipped)
    {
        var back = SettingsTransfer.Copy(machine.Load(), machineProtector, userProtector, out skipped);
        back.ConsoleBridgeEnabled = marker?.ConsoleBridgeBefore ?? false;
        user.Save(back);
        return back;
    }

    /// <summary>Sicherungen ersetzter Maschinen-Einstellungen. Sie enthalten Maschinen-Schlüssel und gehen beim Entfernen mit.</summary>
    public static IEnumerable<string> Backups(string machineSettingsPath) =>
        Directory.EnumerateFiles(Path.GetDirectoryName(machineSettingsPath)!,
            Path.GetFileNameWithoutExtension(machineSettingsPath) + BackupInfix + "*" + Path.GetExtension(machineSettingsPath));

    /// <summary>Maschinen-Einstellungen ohne Markierung (etwa nach einem abgebrochenen Einrichten) nicht ungesehen ersetzen.</summary>
    private static string? BackUp(string machineSettingsPath, DateTime now)
    {
        if (!File.Exists(machineSettingsPath)) return null;
        var backup = Path.Combine(Path.GetDirectoryName(machineSettingsPath)!,
            $"{Path.GetFileNameWithoutExtension(machineSettingsPath)}{BackupInfix}{now:yyyyMMdd-HHmmss}{Path.GetExtension(machineSettingsPath)}");
        File.Copy(machineSettingsPath, backup, overwrite: true);
        return backup;
    }
}
