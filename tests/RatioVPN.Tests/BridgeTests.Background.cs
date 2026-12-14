using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using RatioVPN.Core;
using RatioVPN.Core.Routing;
using RatioVPN.Core.Settings;
using RatioVPN.Core.Windows;

/// <summary>Schutz mit erkennbarer Kennung: entschlüsselt nur, was es selbst verschlüsselt hat (wie DPAPI je Konto bzw. Maschine).</summary>
sealed class TagProtector : ISecretProtector
{
    private readonly string _tag;

    public TagProtector(string tag) => _tag = tag + ":";

    public string Protect(string plain) => _tag + Convert.ToBase64String(Encoding.UTF8.GetBytes(plain));

    public string Unprotect(string protectedText) =>
        protectedText.StartsWith(_tag, StringComparison.Ordinal)
            ? Encoding.UTF8.GetString(Convert.FromBase64String(protectedText[_tag.Length..]))
            : throw new CryptographicException("Schlüssel gehört einem anderen Bereich");
}

static partial class BridgeTests
{
    // ------------------------------------------------------------ Aufgabe „Ratio VPN Hintergrund“
    static void BackgroundTaskDefinition(Checker Check)
    {
        Console.WriteLine("Hintergrundmodus – Aufgabe für die Aufgabenplanung:");
        const string exe = @"C:\Program Files\Ratio VPN & Co\RatioVPN.exe";
        var xml = BackgroundTaskXml.Build(exe);
        var doc = XDocument.Parse(xml);
        XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        string? Value(params string[] path)
        {
            XElement? e = doc.Root;
            foreach (var name in path) e = e?.Element(ns + name);
            return e?.Value;
        }
        Check("UTF-16-Deklaration (schtasks /XML erwartet UTF-16)", xml.StartsWith("<?xml version=\"1.0\" encoding=\"UTF-16\"?>"));
        Check("Läuft als SYSTEM mit höchsten Rechten",
            Value("Principals", "Principal", "UserId") == "S-1-5-18" && Value("Principals", "Principal", "RunLevel") == "HighestAvailable");
        Check("Startet beim Systemstart (ONSTART)", doc.Root?.Element(ns + "Triggers")?.Element(ns + "BootTrigger") != null
            && Value("Triggers", "BootTrigger", "Enabled") == "true");
        Check("Neustart bei Fehler jede Minute, dreimal",
            Value("Settings", "RestartOnFailure", "Interval") == "PT1M" && Value("Settings", "RestartOnFailure", "Count") == "3");
        Check("Kein Zeitlimit, auch im Akkubetrieb, normale Priorität",
            Value("Settings", "ExecutionTimeLimit") == "PT0S" && Value("Settings", "DisallowStartIfOnBatteries") == "false"
            && Value("Settings", "StopIfGoingOnBatteries") == "false" && Value("Settings", "Priority") == "4");
        var principalId = doc.Root?.Element(ns + "Principals")?.Element(ns + "Principal")?.Attribute("id")?.Value;
        Check("Aktion nutzt das SYSTEM-Konto der Aufgabe", principalId != null
            && doc.Root?.Element(ns + "Actions")?.Attribute("Context")?.Value == principalId);
        Check("Startet RatioVPN.exe --hintergrund (Pfad mit Leerzeichen und & sicher eingetragen)",
            Value("Actions", "Exec", "Arguments") == "--hintergrund" && Value("Actions", "Exec", "Command") == $"\"{exe}\""
            && TaskXml.CommandPath(xml) == exe && xml.Contains("&amp; Co"));
        Check("Name der Aufgabe", BackgroundTaskXml.TaskName == "Ratio VPN Hintergrund");
    }

    // ------------------------------------------------------------ Wo die Einstellungen liegen
    static void SettingsLocations(Checker Check)
    {
        Console.WriteLine("Hintergrundmodus – Ort der Einstellungen:");
        var root = Path.Combine(Path.GetTempPath(), "ratiovpn-location-" + Guid.NewGuid().ToString("N"));
        var user = Path.Combine(root, "user");
        var machine = Path.Combine(root, "machine");
        Directory.CreateDirectory(user);
        Directory.CreateDirectory(machine);
        try
        {
            var checkedFolders = new List<string>();
            bool Trusted(string folder)
            {
                checkedFolders.Add(folder);
                return true;
            }
            var none = SettingsLocation.Select(user, machine, Trusted);
            Check("Ohne Markierung: Benutzerprofil", !none.IsMachine && none.SettingsPath == Path.Combine(user, "settings.json") && !none.MachineFolderUntrusted);
            File.WriteAllText(SettingsLocation.MarkerPath(machine), "");
            var marked = SettingsLocation.Select(user, machine, Trusted);
            Check("Mit Markierung und abgesichertem Ordner: Maschine",
                marked.IsMachine && marked.SettingsPath == Path.Combine(machine, "settings.json") && checkedFolders.SequenceEqual(new[] { machine })
                && !marked.MachineFolderUntrusted);
            var foreign = SettingsLocation.Select(user, machine, _ => false);
            Check("Markierung in einem fremden Ordner zählt nicht, wird aber gemeldet", !foreign.IsMachine && foreign.Folder == user && foreign.MachineFolderUntrusted);
            Check("Maschinenordner liegt unter ProgramData",
                SettingsLocation.Machine.IsMachine && SettingsLocation.MachineFolder.EndsWith("RatioVPN")
                && SettingsLocation.MachineFolder.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    // ------------------------------------------------------------ Einstellungen umziehen
    static void SettingsTransfers(Checker Check)
    {
        Console.WriteLine("Hintergrundmodus – Einstellungen umziehen und neu verschlüsseln:");
        var userProtector = new TagProtector("benutzer");
        var machineProtector = new TagProtector("maschine");
        var foreignProtector = new TagProtector("fremd");
        var source = new AppSettings { KillSwitch = false, DnsMode = "off" };
        source.Tunnels.Add(new TunnelEntry { Id = "de", Name = "DE-1", ProtectedConfig = userProtector.Protect("[Interface] de"), CountryOverride = "DE" });
        source.Tunnels.Add(new TunnelEntry { Id = "nl", Name = "NL-1", ProtectedConfig = foreignProtector.Protect("[Interface] nl") });
        source.Rules.Add(new RuleEntry { ExePath = @"C:\Chrome\chrome.exe", DisplayName = "Chrome", TunnelId = "!", Country = "IN" });
        source.AutoRules = new List<AutoRuleEntry> { new() { Name = "Minecraft", ExeNames = "javaw.exe" } };
        var sourceDe = source.Tunnels[0].ProtectedConfig;

        var machine = SettingsTransfer.Copy(source, userProtector, machineProtector, out var skipped);
        Check("Schlüssel werden für die Maschine neu verschlüsselt",
            machineProtector.Unprotect(machine.Tunnels[0].ProtectedConfig) == "[Interface] de" && machine.Tunnels[0].ProtectedConfig != sourceDe);
        Check("Nicht lesbarer Schlüssel bleibt unverändert und wird gemeldet",
            machine.Tunnels[1].ProtectedConfig == source.Tunnels[1].ProtectedConfig && skipped.Count == 1 && skipped[0].StartsWith("NL-1: "),
            string.Join(" | ", skipped));
        Check("Regeln, Automatik, Länder und Schalter kommen mit",
            machine.Rules.Single().Country == "IN" && machine.AutoRules?.Single().Name == "Minecraft" && machine.Tunnels[0].CountryOverride == "DE"
            && !machine.KillSwitch && machine.DnsMode == "off");
        machine.Rules.Clear();
        machine.Tunnels[0].Name = "geändert";
        Check("Die Kopie ist unabhängig vom Original",
            source.Rules.Count == 1 && source.Tunnels[0].Name == "DE-1" && source.Tunnels[0].ProtectedConfig == sourceDe);

        var back = SettingsTransfer.Copy(machine, machineProtector, userProtector, out var skippedBack);
        Check("Zurück ins Benutzerprofil: dieselben Schlüssel wie vorher",
            userProtector.Unprotect(back.Tunnels[0].ProtectedConfig) == "[Interface] de"
            && back.Tunnels[1].ProtectedConfig == source.Tunnels[1].ProtectedConfig && skippedBack.Count == 1);

        var dir = Path.Combine(Path.GetTempPath(), "ratiovpn-transfer-" + Guid.NewGuid().ToString("N"));
        try
        {
            machine.ConsoleBridgeEnabled = true;
            var store = new SettingsStore(Path.Combine(dir, "settings.json"));
            store.Save(machine);
            var loaded = store.Load();
            Check("„Ratio Console erlauben“ wird gespeichert, ist sonst aus",
                loaded.ConsoleBridgeEnabled && !new AppSettings().ConsoleBridgeEnabled
                && machineProtector.Unprotect(loaded.Tunnels[0].ProtectedConfig) == "[Interface] de");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // ------------------------------------------------------------ Einrichten wiederholen und entfernen
    static void BackgroundSetupSettings(Checker Check)
    {
        Console.WriteLine("Hintergrundmodus – Einrichten wiederholen, entfernen, Markierung:");
        var userProtector = new TagProtector("benutzer");
        var machineProtector = new TagProtector("maschine");
        var root = Path.Combine(Path.GetTempPath(), "ratiovpn-setup-" + Guid.NewGuid().ToString("N"));
        var userStore = new SettingsStore(Path.Combine(root, "user", "settings.json"));
        var machineStore = new SettingsStore(Path.Combine(root, "machine", "settings.json"));
        var markerPath = SettingsLocation.MarkerPath(Path.Combine(root, "machine"));
        var now = new DateTime(2026, 12, 14, 10, 0, 0);
        try
        {
            var user = new AppSettings();
            user.Tunnels.Add(new TunnelEntry { Id = "de", Name = "DE-1", ProtectedConfig = userProtector.Protect("[Interface] de") });
            userStore.Save(user);

            var first = BackgroundSettings.Install(userStore, machineStore, BackgroundMarker.Read(markerPath), userProtector, machineProtector, now);
            Check("Erstes Einrichten übernimmt das Benutzerprofil, Ratio Console an, „vorher aus“ gemerkt",
                !first.Kept && first.BackupPath == null && first.Marker.ConsoleBridgeBefore == false
                && machineStore.Load() is { ConsoleBridgeEnabled: true } m && machineProtector.Unprotect(m.Tunnels.Single().ProtectedConfig) == "[Interface] de");
            first.Marker.Write(markerPath);

            // Seitdem speichern Oberfläche und Hintergrund nur maschinenweit.
            var changed = machineStore.Load();
            changed.Tunnels.Add(new TunnelEntry { Id = "nl", Name = "NL-neu", ProtectedConfig = machineProtector.Protect("[Interface] nl") });
            changed.Rules.Add(new RuleEntry { ExePath = @"C:\Chrome\chrome.exe", DisplayName = "Chrome", TunnelId = "nl" });
            changed.ConsoleBridgeEnabled = false;
            machineStore.Save(changed);

            var again = BackgroundSettings.Install(userStore, machineStore, BackgroundMarker.Read(markerPath), userProtector, machineProtector, now.AddDays(30));
            var kept = machineStore.Load();
            Check("Erneutes Einrichten behält die Maschinen-Einstellungen (neue Verbindung samt Schlüssel, Regeln)",
                again.Kept && kept.Tunnels.Count == 2 && machineProtector.Unprotect(kept.Tunnels[1].ProtectedConfig) == "[Interface] nl"
                && kept.Rules.Single().TunnelId == "nl" && again.BackupPath == null,
                string.Join(", ", kept.Tunnels.Select(t => t.Name)));
            Check("… schaltet Ratio Console wieder ein und behält die alte Markierung",
                kept.ConsoleBridgeEnabled && again.Marker == first.Marker);
            Check("… das Benutzerprofil bleibt unberührt", userStore.Load().Tunnels.Count == 1);

            var back = BackgroundSettings.Remove(machineStore, userStore, BackgroundMarker.Read(markerPath), machineProtector, userProtector, out var skipped);
            var restored = userStore.Load();
            Check("Entfernen bringt den neuesten Stand ins Profil, Schlüssel fürs Konto",
                skipped.Count == 0 && restored.Tunnels.Count == 2 && userProtector.Unprotect(restored.Tunnels[1].ProtectedConfig) == "[Interface] nl");
            Check("… und stellt „Ratio Console erlauben“ wie vor der Einrichtung (aus)", !back.ConsoleBridgeEnabled && !restored.ConsoleBridgeEnabled);

            user.ConsoleBridgeEnabled = true;
            userStore.Save(user);
            File.Delete(markerPath);
            var withBridge = BackgroundSettings.Install(userStore, machineStore, BackgroundMarker.Read(markerPath), userProtector, machineProtector, now);
            var backups = BackgroundSettings.Backups(machineStore.FilePath).ToList();
            Check("Maschinen-Einstellungen ohne Markierung werden vor dem Ersetzen gesichert",
                !withBridge.Kept && withBridge.BackupPath != null && backups.SequenceEqual(new[] { withBridge.BackupPath })
                && new SettingsStore(withBridge.BackupPath).Load().Tunnels.Count == 2,
                string.Join(", ", backups));
            withBridge.Marker.Write(markerPath);
            var backOn = BackgroundSettings.Remove(machineStore, userStore, BackgroundMarker.Read(markerPath), machineProtector, userProtector, out _);
            Check("War Ratio Console vorher erlaubt, bleibt es das nach dem Entfernen", withBridge.Marker.ConsoleBridgeBefore && backOn.ConsoleBridgeEnabled);

            File.WriteAllText(markerPath, now.ToString("O"));
            var oldMarker = BackgroundMarker.Read(markerPath);
            Check("Markierung: fehlt → keine, nur Zeitpunkt (älteres Format) → „vorher aus“",
                BackgroundMarker.Read(markerPath + ".fehlt") == null && oldMarker is { ConsoleBridgeBefore: false });
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    // ------------------------------------------------------------ Automatik ohne Fenster
    static void BackgroundTitleRuleBlocks(Checker Check)
    {
        Console.WriteLine("Hintergrundmodus – Blockaden von Automatik-Regeln mit Fenstertitel:");
        var dir = Path.Combine(Path.GetTempPath(), "ratiovpn-titleblock-" + Guid.NewGuid().ToString("N"));
        var c = new VpnController(new SettingsStore(Path.Combine(dir, "settings.json")), new PlainProtector(), new FakeLookup(), null);
        try
        {
            c.Start();
            c.Settings.AutoRules = new List<AutoRuleEntry> { new() { Name = "Minecraft", ExeNames = "javaw.exe", TitlePattern = "^Minecraft", Country = "DE" } };
            const string javaw = @"C:\Java\javaw.exe";
            int pid = Environment.ProcessId;
            var background = new AutoPilot(c) { SeesWindows = false };

            c.AssignWindow(pid, javaw, "Minecraft 1.21", RoutingEngine.BlockRule, auto: true);
            background.Step(SystemSnapshot.Empty);
            Check("Ohne Fenster bleibt die Blockade einer Regel mit Fenstertitel (keine echte IP)",
                c.WindowRuleFor(pid) == RoutingEngine.BlockRule, c.WindowRuleFor(pid) ?? "(keine Regel)");

            c.AssignWindow(pid, @"C:\Tools\bot.exe", "Bot", RoutingEngine.BlockRule, auto: true);
            background.Step(SystemSnapshot.Empty);
            Check("… eine Blockade für ein Programm ohne solche Regel geht wie bisher", c.WindowRuleFor(pid) == null);

            c.AssignWindow(pid, javaw, "Minecraft 1.21", RoutingEngine.BlockRule, auto: true);
            new AutoPilot(c).Step(SystemSnapshot.Empty);
            Check("Mit Fenstern (Oberfläche): ein Fenster, das nicht mehr passt, wird wie bisher freigegeben", c.WindowRuleFor(pid) == null);
        }
        finally
        {
            c.Dispose();
            Directory.Delete(dir, true);
        }
    }
}
