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

    public static string UserFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppFolderName);

    public static string MachineFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), AppFolderName);

    public static SettingsLocation User => new(UserFolder, IsMachine: false);

    public static SettingsLocation Machine => new(MachineFolder, IsMachine: true);

    public static string MarkerPath(string machineFolder) => Path.Combine(machineFolder, MarkerFileName);

    /// <param name="isTrusted">Prüft die Rechte des Maschinenordners (unter Windows: Besitz und Zugriff nur SYSTEM und Administratoren).</param>
    public static SettingsLocation Select(string userFolder, string machineFolder, Func<string, bool> isTrusted) =>
        File.Exists(MarkerPath(machineFolder)) && isTrusted(machineFolder)
            ? new SettingsLocation(machineFolder, IsMachine: true)
            : new SettingsLocation(userFolder, IsMachine: false);
}
