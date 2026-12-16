namespace RatioVPN.Core.Settings;

/// <summary>
/// Wo die Einstellungen liegen: im Benutzerprofil oder, solange der Hintergrundmodus eingerichtet ist, maschinenweit in
/// %ProgramData%\RatioVPN. Eingerichtet heißt: dort liegt die Markierungsdatei, und der Ordner gehört SYSTEM oder den
/// Administratoren (sonst könnte ein anderes Konto Einstellungen unterschieben).
/// </summary>
public sealed record SettingsLocation(string Folder, bool IsMachine)
{
    public const string AppFolderName = "RatioVPN";
    public const string SettingsFileName = "settings.json";
    public const string MarkerFileName = "hintergrund-eingerichtet";

    public string SettingsPath => Path.Combine(Folder, SettingsFileName);

    /// <summary>
    /// Die Markierung liegt da, aber der Ordner ist nicht mehr abgesichert (etwa weil jemand seine Rechte erweitert hat). Dann
    /// gilt das Benutzerprofil, und Oberfläche und Hintergrund müssen sagen, dass die Einrichtung zu wiederholen ist.
    /// </summary>
    public bool MachineFolderUntrusted { get; init; }

    public static string UserFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppFolderName);

    public static string MachineFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), AppFolderName);

    public static SettingsLocation User => new(UserFolder, IsMachine: false);

    public static SettingsLocation Machine => new(MachineFolder, IsMachine: true);

    public static string MarkerPath(string machineFolder) => Path.Combine(machineFolder, MarkerFileName);

    /// <param name="isTrusted">Prüft die Rechte des Maschinenordners (unter Windows: Besitz und Zugriff nur SYSTEM und Administratoren).</param>
    public static SettingsLocation Select(string userFolder, string machineFolder, Func<string, bool> isTrusted)
    {
        if (!File.Exists(MarkerPath(machineFolder))) return new SettingsLocation(userFolder, IsMachine: false);
        if (isTrusted(machineFolder)) return new SettingsLocation(machineFolder, IsMachine: true);
        return new SettingsLocation(userFolder, IsMachine: false) { MachineFolderUntrusted = true };
    }
}
