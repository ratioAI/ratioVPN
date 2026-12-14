namespace RatioConsole.Core.Library.Scanners;

/// <summary>Ein Eintrag aus „Installierte Apps“ (Uninstall-Schlüssel in HKLM).</summary>
internal sealed record UninstallEntry(string? DisplayName, string? Publisher, string? InstallLocation, string? UninstallString);

/// <summary>Liest die Uninstall-Schlüssel aus der 64-Bit- und der 32-Bit-Ansicht, weil Launcher in beide schreiben.</summary>
internal static class UninstallEntries
{
    private const string SteamKeyPrefix = "Steam App ";
    private const string SteamUninstallUri = "steam://";

    private static readonly string[] Roots =
    [
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
        @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
    ];

    /// <summary>
    /// Ohne die Einträge, die Steam für seine eigenen Spiele schreibt („Steam App 1517290“, Deinstallieren über
    /// steam://): Ein bei Steam gekauftes Spiel von EA oder Blizzard gehört zu Steam und startet nur dort richtig.
    /// </summary>
    public static IEnumerable<UninstallEntry> ByPublisher(IRegistryReader registry, string publisher) =>
        Roots.SelectMany(root => registry.GetSubKeyNames(RegistryRoot.LocalMachine, root)
                .Where(name => !name.StartsWith(SteamKeyPrefix, StringComparison.OrdinalIgnoreCase))
                .Select(name => Read(registry, root, name)))
            .Where(entry => string.Equals(entry.Publisher, publisher, StringComparison.OrdinalIgnoreCase))
            .Where(entry => entry.UninstallString?.Contains(SteamUninstallUri, StringComparison.OrdinalIgnoreCase) != true);

    public static string? DisplayNameOf(IRegistryReader registry, string keyName) =>
        Roots.Select(root => ScanInput.Clean(registry.GetString(RegistryRoot.LocalMachine, $@"{root}\{keyName}", "DisplayName")))
            .FirstOrDefault(name => name is not null);

    private static UninstallEntry Read(IRegistryReader registry, string root, string keyName)
    {
        var key = $@"{root}\{keyName}";
        string? Value(string name) => ScanInput.Clean(registry.GetString(RegistryRoot.LocalMachine, key, name));
        return new UninstallEntry(Value("DisplayName"), Value("Publisher"), Value("InstallLocation"), Value("UninstallString"));
    }
}
