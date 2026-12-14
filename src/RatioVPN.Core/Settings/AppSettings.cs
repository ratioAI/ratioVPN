using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RatioVPN.Core.Settings;

public sealed class TunnelEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";
    /// <summary>Verschlüsselter (DPAPI) Inhalt der .conf-Datei, Base64.</summary>
    public string ProtectedConfig { get; set; } = "";
    public bool Enabled { get; set; } = true;
    /// <summary>Zuletzt geprüfte öffentliche IP über diese Verbindung ("" = unbekannt).</summary>
    public string LastPublicIp { get; set; } = "";
    public DateTime? LastPublicIpAt { get; set; }
    /// <summary>Zuletzt erkanntes Land (ISO-Code, "" = unbekannt). Gilt erst nach Bestätigung in der Sitzung.</summary>
    public string DetectedCountry { get; set; } = "";
    public DateTime? DetectedCountryAt { get; set; }
    /// <summary>Von Hand gesetztes Land ("" = automatisch). Hat Vorrang vor der Erkennung.</summary>
    public string CountryOverride { get; set; } = "";
}

public sealed class RuleEntry
{
    public string ExePath { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string TunnelId { get; set; } = "";
    /// <summary>Gewähltes Land ("" = feste Verbindung). TunnelId hält dann den zugeteilten Server oder "!".</summary>
    public string Country { get; set; } = "";
}

/// <summary>Regel für einen einzelnen laufenden Prozess (gilt, solange er läuft).</summary>
public sealed class WindowRuleEntry
{
    public int Pid { get; set; }
    /// <summary>Startzeit des Prozesses – schützt davor, dass eine wiederverwendete PID die Regel erbt.</summary>
    public long StartTimeTicks { get; set; }
    public string ExePath { get; set; } = "";
    public string Title { get; set; } = "";
    /// <summary>Tunnel-ID, "" für "ohne VPN" oder "!" für "blockiert".</summary>
    public string TunnelId { get; set; } = "";
    /// <summary>Von der Automatik gesetzt (darf sie wieder aufheben), sonst vom Nutzer.</summary>
    public bool Auto { get; set; }
}

/// <summary>Einstellungen der Automatik (unbeaufsichtigter Betrieb).</summary>
public sealed class AutoPilotSettings
{
    public bool Enabled { get; set; } = true;
    /// <summary>Regulärer Ausdruck für Fenstertitel, die automatisch eine eigene Verbindung bekommen.</summary>
    public string TitlePattern { get; set; } = @"Minecraft\*?\s*26\.2(?!\d)";
    public string DiscordWebhookUrl { get; set; } = "";
    /// <summary>Nach so vielen Sekunden ohne Antwort gilt eine Verbindung als ausgefallen (10–300).</summary>
    public int FailAfterSeconds { get; set; } = 25;
}

public sealed class AppSettings
{
    public AutoPilotSettings AutoPilot { get; set; } = new();
    /// <summary>Automatik-Regeln. null = noch nie angelegt (dann wird die alte Minecraft-Einstellung übernommen).</summary>
    public List<AutoRuleEntry>? AutoRules { get; set; }
    public UiSettings Ui { get; set; } = new();
    public List<WindowRuleEntry> WindowRules { get; set; } = new();
    public List<TunnelEntry> Tunnels { get; set; } = new();
    public List<RuleEntry> Rules { get; set; } = new();
    public bool KillSwitch { get; set; } = true;
    /// <summary>Namensauflösung durch das VPN: "auto", "off" oder eine Tunnel-ID.</summary>
    public string DnsMode { get; set; } = "auto";
    /// <summary>Passende Länder-Tipps von selbst vorschlagen.</summary>
    public SuggestionSettings Suggestions { get; set; } = new();
    public bool StartMinimized { get; set; }
    public bool MinimizeToTray { get; set; } = true;
    /// <summary>„Ratio Console erlauben“: Befehle über die Pipe und lokaler Proxy für Ratio Console. Aus, bis es jemand einschaltet.</summary>
    public bool ConsoleBridgeEnabled { get; set; }
}

/// <summary>Tipp-Vorschläge: Hauptschalter und dauerhaft weggeklickte Tipps (nur deren IDs, keine Seitennamen).</summary>
public sealed class SuggestionSettings
{
    public bool Enabled { get; set; } = true;
    public List<string> DismissedTips { get; set; } = new();

    internal bool IsDefault => Enabled && DismissedTips.Count == 0;
}

/// <summary>Schützt die privaten Schlüssel auf der Platte (unter Windows per DPAPI).</summary>
public interface ISecretProtector
{
    string Protect(string plain);
    string Unprotect(string protectedText);
}

/// <summary>Nur für Tests/Nicht-Windows: kein echter Schutz.</summary>
public sealed class PlainProtector : ISecretProtector
{
    public string Protect(string plain) => Convert.ToBase64String(Encoding.UTF8.GetBytes(plain));
    public string Unprotect(string p) => Encoding.UTF8.GetString(Convert.FromBase64String(p));
}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public string FilePath { get; }

    public SettingsStore(string? path = null)
    {
        FilePath = path ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RatioVPN", "settings.json");
    }

    /// <summary>
    /// Zweitdatei mit den Teilen, die es erst ab 2.0 gibt. Version 1.0 kennt sie nicht und lässt sie beim Speichern
    /// weg – nach einem Zwischenstart von 1.0 werden sie von hier wiederhergestellt statt neu übernommen.
    /// </summary>
    public string ExtrasPath => Path.Combine(Path.GetDirectoryName(FilePath)!, Path.GetFileNameWithoutExtension(FilePath) + ".v2.json");

    private sealed class Extras
    {
        public List<AutoRuleEntry>? AutoRules { get; set; }
        public UiSettings? Ui { get; set; }
        public Dictionary<string, PublicIp>? PublicIps { get; set; }
        /// <summary>Fensterregeln, die die Automatik gesetzt hat (PID + Startzeit) – 1.0 kennt das Kennzeichen nicht.</summary>
        public List<AutoMark>? AutoWindowRules { get; set; }
        /// <summary>Länderwahl je Programm (ExePath → Land).</summary>
        public Dictionary<string, string>? RuleCountries { get; set; }
        public Dictionary<string, TunnelCountry>? TunnelCountries { get; set; }
        /// <summary>Namensauflösung durch das VPN ("auto", "off" oder Tunnel-ID).</summary>
        public string? DnsMode { get; set; }
        public SuggestionSettings? Suggestions { get; set; }
    }

    private sealed class TunnelCountry
    {
        public string Detected { get; set; } = "";
        public DateTime? At { get; set; }
        public string Override { get; set; } = "";
    }

    private sealed class AutoMark
    {
        public int Pid { get; set; }
        public long StartTimeTicks { get; set; }
    }

    private sealed class PublicIp
    {
        public string Ip { get; set; } = "";
        public DateTime? At { get; set; }
    }

    /// <summary>Beim letzten Laden wurden die 2.0-Teile aus der Zweitdatei wiederhergestellt (dann neu speichern).</summary>
    public bool RestoredExtras { get; private set; }

    public AppSettings Load()
    {
        RestoredExtras = false;
        AppSettings? s = null;
        try
        {
            if (File.Exists(FilePath))
                s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options);
        }
        catch
        {
            // Defekte Datei sichern statt alles zu verlieren
            try { File.Copy(FilePath, FilePath + ".defekt", true); } catch { }
        }
        s ??= new AppSettings();
        s.Suggestions ??= new SuggestionSettings();
        s.Suggestions.DismissedTips ??= new List<string>();
        if (s.AutoRules == null) RestoreExtras(s); // zuletzt von 1.0 gespeichert (oder erster Start von 2.0)
        return s;
    }

    private void RestoreExtras(AppSettings s)
    {
        try
        {
            if (!File.Exists(ExtrasPath)) return;
            var x = JsonSerializer.Deserialize<Extras>(File.ReadAllText(ExtrasPath), Options);
            if (x?.AutoRules == null) return;
            s.AutoRules = x.AutoRules;
            RestoredExtras = true;
            if (x.Ui != null) s.Ui = x.Ui;
            foreach (var t in s.Tunnels)
            {
                if (string.IsNullOrEmpty(t.LastPublicIp) && x.PublicIps != null && x.PublicIps.TryGetValue(t.Id, out var ip))
                {
                    t.LastPublicIp = ip.Ip;
                    t.LastPublicIpAt = ip.At;
                }
            }
            if (x.RuleCountries != null)
                foreach (var r in s.Rules)
                    if (r.Country.Length == 0 && x.RuleCountries.TryGetValue(r.ExePath, out var rc)) r.Country = rc;
            if (x.TunnelCountries != null)
                foreach (var t in s.Tunnels)
                {
                    if (!x.TunnelCountries.TryGetValue(t.Id, out var tc)) continue;
                    if (t.DetectedCountry.Length == 0) { t.DetectedCountry = tc.Detected; t.DetectedCountryAt = tc.At; }
                    if (t.CountryOverride.Length == 0) t.CountryOverride = tc.Override;
                }
            if (!string.IsNullOrEmpty(x.DnsMode) && s.DnsMode == "auto") s.DnsMode = x.DnsMode;
            if (x.Suggestions != null && s.Suggestions.IsDefault)
                s.Suggestions = new SuggestionSettings { Enabled = x.Suggestions.Enabled, DismissedTips = x.Suggestions.DismissedTips ?? new() };
            if (x.AutoWindowRules != null)
                foreach (var r in s.WindowRules)
                    if (x.AutoWindowRules.Any(m => m.Pid == r.Pid && m.StartTimeTicks == r.StartTimeTicks)) r.Auto = true;
        }
        catch
        {
            // Zweitdatei kaputt: dann wie bisher neu übernehmen
        }
    }

    public void Save(AppSettings s)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(s, Options));
        File.Move(tmp, FilePath, overwrite: true);
        if (s.AutoRules == null) return;
        var extras = new Extras
        {
            AutoRules = s.AutoRules,
            Ui = s.Ui,
            PublicIps = s.Tunnels.Where(t => !string.IsNullOrEmpty(t.LastPublicIp)).GroupBy(t => t.Id)
                .ToDictionary(g => g.Key, g => new PublicIp { Ip = g.First().LastPublicIp, At = g.First().LastPublicIpAt }),
            AutoWindowRules = s.WindowRules.Where(r => r.Auto).Select(r => new AutoMark { Pid = r.Pid, StartTimeTicks = r.StartTimeTicks }).ToList(),
            RuleCountries = s.Rules.Where(r => r.Country.Length > 0).GroupBy(r => r.ExePath, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Country, StringComparer.OrdinalIgnoreCase),
            TunnelCountries = s.Tunnels.Where(t => t.DetectedCountry.Length > 0 || t.CountryOverride.Length > 0).GroupBy(t => t.Id)
                .ToDictionary(g => g.Key, g => new TunnelCountry { Detected = g.First().DetectedCountry, At = g.First().DetectedCountryAt, Override = g.First().CountryOverride }),
            DnsMode = s.DnsMode,
            Suggestions = s.Suggestions,
        };
        var xtmp = ExtrasPath + ".tmp";
        File.WriteAllText(xtmp, JsonSerializer.Serialize(extras, Options));
        File.Move(xtmp, ExtrasPath, overwrite: true);
    }
}
