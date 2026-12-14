using System.Diagnostics;
using RatioVPN.Core.Countries;
using RatioVPN.Core.Routing;
using RatioVPN.Core.Settings;
using RatioVPN.Core.WireGuard;
using RatioVPN.Core.L10n;

namespace RatioVPN.Core;

/// <summary>Quelle der abgefangenen Pakete (unter Windows: WinDivert).</summary>
public interface IPacketCapture : IPacketInjector
{
    void Start(RoutingEngine engine, int workerCount = 0);
    void Stop();
    bool IsRunning { get; }
    /// <summary>Nur DNS (Port 53) abfangen statt allen Verkehrs. Läuft der Fang, wird ohne Lücke umgestellt.</summary>
    void SetScope(bool dnsOnly);
}

/// <summary>
/// Verbindet Einstellungen, Tunnel, Regeln und Paketfang. Die Oberfläche spricht nur mit dieser Klasse.
/// </summary>
public sealed class VpnController : IDisposable
{
    private readonly SettingsStore _store;
    private readonly ISecretProtector _protector;
    private readonly IPacketCapture? _capture;
    private readonly Dictionary<string, WgTunnel> _tunnels = new();
    private readonly object _lock = new();
    private readonly Dictionary<string, string> _tempRules = new(StringComparer.OrdinalIgnoreCase);

    public AppSettings Settings { get; private set; } = new();

    /// <summary>Fehler beim Einschalten der Paketumleitung (z. B. Treiber blockiert), sonst null.</summary>
    public string? CaptureError { get; private set; }
    private readonly object _captureLock = new();
    private bool _captureUsable;
    private bool _captureWanted;
    /// <summary>Filter des laufenden Fangs (true = nur DNS). Port-Regeln greifen nur mit vollem Filter.</summary>
    private bool _isRunningDnsOnly = true;
    /// <summary>Programm- oder Fensterregeln mit Verbindung vorhanden (zuletzt von ApplyRules ermittelt).</summary>
    private volatile bool _hasProgramRules;
    /// <summary>Nutzer je Port-Regel: ein Port kann wiederverwendet werden, während die Regel seines Vorgängers noch steht.</summary>
    private readonly Dictionary<(byte Protocol, ushort Port), int> _portRuleUsers = new();
    /// <summary>Nach Dispose darf nichts die Umleitung wieder öffnen (z. B. eine noch laufende IP-Prüfung).</summary>
    private bool _disposed;

    /// <summary>Öffentliche IPs dürfen nur mit laufender Umleitung geprüft werden – sonst käme die echte IP heraus.</summary>
    public bool CanCheckPublicIp => _capture != null && _captureUsable && CaptureError == null;

    /// <summary>Erneuter Versuch, wenn die Umleitung gebraucht wird, aber nicht läuft (regelmäßig aufrufen).</summary>
    public void RetryCapture()
    {
        if (_capture != null && _captureUsable && _captureWanted && !_capture.IsRunning) UpdateCapture();
    }
    public RoutingEngine Engine { get; }

    /// <summary>Etwas hat sich geändert (Tunnelstatus, Regeln …). Kann aus beliebigem Thread kommen.</summary>
    public event Action? Changed;

    /// <summary>PID → Programm (auch für die Tipp-Vorschläge).</summary>
    public IProcessLookup Lookup { get; }

    public VpnController(SettingsStore store, ISecretProtector protector, IProcessLookup lookup, IPacketCapture? capture)
    {
        _store = store;
        _protector = protector;
        _capture = capture;
        Lookup = lookup;
        Engine = new RoutingEngine(lookup, capture ?? (IPacketInjector)new NullInjector());
    }

    private sealed class NullInjector : IPacketInjector
    {
        public void InjectInbound(byte[] packet, int length, uint ifIdx, uint subIfIdx) { }
    }

    public IReadOnlyList<WgTunnel> Tunnels
    {
        get { lock (_lock) return Settings.Tunnels.Where(t => _tunnels.ContainsKey(t.Id)).Select(t => _tunnels[t.Id]).ToList(); }
    }

    public WgTunnel? GetTunnel(string id) { lock (_lock) return _tunnels.GetValueOrDefault(id); }

    /// <summary>Lädt Einstellungen und startet den Paketfang. Fehler (z. B. Treiber) werden geworfen.</summary>
    public List<string> Start()
    {
        var problems = new List<string>();
        Settings = _store.Load();
        if (AutoRuleMigration.Apply(Settings) || _store.RestoredExtras) Save();
        Engine.KillSwitch = Settings.KillSwitch;

        foreach (var entry in Settings.Tunnels.ToList())
        {
            try
            {
                var cfg = WgConfig.Parse(_protector.Unprotect(entry.ProtectedConfig));
                AddTunnelInternal(entry, cfg);
            }
            catch (Exception ex)
            {
                problems.Add(L.T("controller.loadFailed", entry.Name, ex.Message));
            }
        }
        PruneWindowRules(save: false);
        BlockUnconfirmedCountryRules();
        // Einmal öffnen, damit Treiberprobleme sofort beim Start auffallen (Fehler gehen an den Aufrufer).
        if (_capture != null)
        {
            _capture.Start(Engine);
            _captureUsable = true;
        }
        ApplyRules(); // schließt die Umleitung wieder, wenn noch keine Regel existiert

        foreach (var id in Settings.Rules.Select(r => r.TunnelId).Concat(Settings.WindowRules.Select(r => r.TunnelId)).Distinct())
            StartIfEnabled(id);
        return problems;
    }

    /// <summary>
    /// Nach dem Laden ist kein Land bestätigt: Programme mit Länderwahl und Automatik-Fenster, die zu einer Regel mit Land
    /// gehören können, bleiben blockiert, bis Zuteiler bzw. Automatik einen bestätigten Server vergeben – sonst liefen
    /// sie bis zum ersten Takt über den gespeicherten, womöglich verlegten Server.
    /// </summary>
    private void BlockUnconfirmedCountryRules()
    {
        foreach (var r in Settings.Rules.Where(r => r.Country.Length > 0)) r.TunnelId = RoutingEngine.BlockRule;
        var countryRules = (Settings.AutoRules ?? new()).Where(r => r.Enabled && r.Country.Length > 0).ToList();
        if (countryRules.Count == 0) return;
        foreach (var w in Settings.WindowRules.Where(w => w.Auto && w.TunnelId.Length > 0))
        {
            // Windows-Pfade auch unter Linux (Tests/CI) zerlegen: Path.GetFileName kennt dort nur '/'.
            var exe = w.ExePath[(w.ExePath.LastIndexOfAny(new[] { '\\', '/' }) + 1)..].Trim().ToLowerInvariant();
            if (countryRules.Any(r => r.ExeList().Count == 0 || r.ExeList().Contains(exe))) w.TunnelId = RoutingEngine.BlockRule;
        }
    }

    private void AddTunnelInternal(TunnelEntry entry, WgConfig cfg)
    {
        var t = new WgTunnel(entry.Id, entry.Name, cfg);
        t.StateChanged += _ => RaiseChanged();
        lock (_lock) _tunnels[entry.Id] = t;
        Engine.AddTunnel(t);
        Engine.SetTunnelEnabled(entry.Id, entry.Enabled);
    }

    private void StartIfEnabled(string id)
    {
        var entry = Settings.Tunnels.FirstOrDefault(t => t.Id == id);
        var t = GetTunnel(id);
        if (entry == null || t == null || !entry.Enabled) return;
        ThreadPool.QueueUserWorkItem(_ => { try { t.Start(); } catch { } });
    }

    // ---------------- Verbindungen ----------------

    /// <summary>Importiert eine WireGuard-.conf. Wirft FormatException bei ungültigem Inhalt.</summary>
    public WgTunnel ImportConfig(string fileName, string text)
    {
        var cfg = WgConfig.Parse(text);
        var entry = new TunnelEntry
        {
            Name = UniqueName(WgConfig.SuggestName(fileName, cfg)),
            ProtectedConfig = _protector.Protect(text),
        };
        Settings.Tunnels.Add(entry);
        AddTunnelInternal(entry, cfg);
        Save();
        RaiseChanged();
        return GetTunnel(entry.Id)!;
    }

    private string UniqueName(string baseName)
    {
        var name = baseName;
        int i = 2;
        while (Settings.Tunnels.Any(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)))
            name = $"{baseName} ({i++})";
        return name;
    }

    public void RenameTunnel(string id, string name)
    {
        var e = Settings.Tunnels.FirstOrDefault(t => t.Id == id);
        if (e == null || string.IsNullOrWhiteSpace(name)) return;
        e.Name = name.Trim();
        var t = GetTunnel(id);
        if (t != null) t.Name = e.Name;
        Save();
        RaiseChanged();
    }

    public void RemoveTunnel(string id)
    {
        Engine.RemoveTunnel(id);
        lock (_lock) _tunnels.Remove(id);
        Settings.Tunnels.RemoveAll(t => t.Id == id);
        // Programme mit Länderwahl behalten ihre Regel: blockiert, bis der Zuteiler einen anderen Server des Landes findet.
        foreach (var r in Settings.Rules.Where(r => r.TunnelId == id && r.Country.Length > 0)) r.TunnelId = RoutingEngine.BlockRule;
        Settings.Rules.RemoveAll(r => r.TunnelId == id);
        Settings.WindowRules.RemoveAll(r => r.TunnelId == id);
        if (Settings.DnsMode == id) Settings.DnsMode = "auto";
        ApplyRules();
        Save();
        RaiseChanged();
    }

    /// <summary>Namensauflösung durch das VPN: "auto", "off" oder eine vorhandene Tunnel-ID (sonst "auto"). Wird gespeichert.</summary>
    public void SetDnsMode(string mode)
    {
        Settings.DnsMode = mode == "off" || Settings.Tunnels.Any(t => t.Id == mode) ? mode : "auto";
        Save();
        RaiseChanged();
    }

    /// <summary>Hauptschalter der Tipp-Vorschläge.</summary>
    public void SetSuggestionsEnabled(bool enabled)
    {
        Settings.Suggestions.Enabled = enabled;
        Save();
        RaiseChanged();
    }

    /// <summary>„Ratio Console erlauben“ ein- oder ausschalten; ausgeschaltet schließt die Anbindung ihre Proxys.</summary>
    public void SetConsoleBridgeEnabled(bool enabled)
    {
        Settings.ConsoleBridgeEnabled = enabled;
        Save();
        RaiseChanged();
    }

    /// <summary>Tipp dauerhaft nicht mehr vorschlagen.</summary>
    public void DismissTip(string tipId)
    {
        if (!Settings.Suggestions.DismissedTips.Contains(tipId)) Settings.Suggestions.DismissedTips.Add(tipId);
        Save();
        RaiseChanged();
    }

    /// <summary>Alle weggeklickten Tipps wieder vorschlagen.</summary>
    public void ResetDismissedTips()
    {
        Settings.Suggestions.DismissedTips.Clear();
        Save();
        RaiseChanged();
    }

    /// <summary>Land einer Verbindung von Hand setzen ("" = automatisch erkennen). Ungültige Codes werden ignoriert.</summary>
    public void SetCountryOverride(string tunnelId, string country)
    {
        var e = Settings.Tunnels.FirstOrDefault(t => t.Id == tunnelId);
        if (e == null) return;
        var code = country.Length == 0 ? "" : CountryNames.Normalize(country);
        if (country.Length > 0 && code.Length == 0) return;
        if (e.CountryOverride == code) return;
        e.CountryOverride = code;
        Save();
        RaiseChanged();
    }

    /// <summary>Eine Programm- oder Fensterregel zeigt auf diese Verbindung.</summary>
    public bool IsTunnelInUse(string id) =>
        Settings.Rules.Any(r => r.TunnelId == id) || Settings.WindowRules.Any(r => r.TunnelId == id);

    public bool IsEnabled(string id) => Settings.Tunnels.FirstOrDefault(t => t.Id == id)?.Enabled ?? false;

    /// <summary>Verbinden (true) oder Trennen (false).</summary>
    public void SetTunnelEnabled(string id, bool enabled)
    {
        var e = Settings.Tunnels.FirstOrDefault(t => t.Id == id);
        var t = GetTunnel(id);
        if (e == null || t == null) return;
        e.Enabled = enabled;
        Engine.SetTunnelEnabled(id, enabled);
        if (enabled) ThreadPool.QueueUserWorkItem(_ => { try { if (t.IsRunning) t.Reconnect(); else t.Start(); } catch { } });
        else t.Stop();
        Save();
        RaiseChanged();
    }

    // ---------------- Programme ----------------

    public string? TunnelFor(string exePath) =>
        Settings.Rules.FirstOrDefault(r => string.Equals(r.ExePath, exePath, StringComparison.OrdinalIgnoreCase))?.TunnelId;

    /// <summary>Weist einem Programm eine Verbindung zu (tunnelId = null → direkt, ohne VPN).</summary>
    public void AssignProgram(string exePath, string displayName, string? tunnelId)
    {
        Settings.Rules.RemoveAll(r => string.Equals(r.ExePath, exePath, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrEmpty(tunnelId))
        {
            Settings.Rules.Add(new RuleEntry { ExePath = exePath, DisplayName = displayName, TunnelId = tunnelId });
            var e = Settings.Tunnels.FirstOrDefault(t => t.Id == tunnelId);
            if (e != null && !e.Enabled)
            {
                e.Enabled = true;
                Engine.SetTunnelEnabled(tunnelId, true);
            }
            StartIfEnabled(tunnelId);
        }
        ApplyRules();
        Save();
        RaiseChanged();
    }

    /// <summary>
    /// Weist einem Programm ein Land zu. Bis der Länder-Zuteiler einen bestätigten Server des Landes gefunden hat,
    /// ist das Programm blockiert (nur Heimnetz) – nie die echte IP, nie ein anderes Land.
    /// </summary>
    public void AssignProgramCountry(string exePath, string displayName, string country)
    {
        Settings.Rules.RemoveAll(r => string.Equals(r.ExePath, exePath, StringComparison.OrdinalIgnoreCase));
        Settings.Rules.Add(new RuleEntry { ExePath = exePath, DisplayName = displayName, TunnelId = RoutingEngine.BlockRule, Country = country.ToUpperInvariant() });
        ApplyRules();
        Save();
        RaiseChanged();
    }

    /// <summary>Gewähltes Land eines Programms ("" = keins).</summary>
    public string CountryFor(string exePath) =>
        Settings.Rules.FirstOrDefault(r => string.Equals(r.ExePath, exePath, StringComparison.OrdinalIgnoreCase))?.Country ?? "";

    /// <summary>Nur den zugeteilten Server einer vorhandenen Regel ändern (Länder-Zuteiler). Land bleibt.</summary>
    internal void SetProgramTunnel(string exePath, string tunnelId)
    {
        var rule = Settings.Rules.FirstOrDefault(r => string.Equals(r.ExePath, exePath, StringComparison.OrdinalIgnoreCase));
        if (rule == null || rule.TunnelId == tunnelId) return;
        rule.TunnelId = tunnelId;
        if (tunnelId != RoutingEngine.BlockRule) StartIfEnabled(tunnelId);
        ApplyRules();
        Save();
        RaiseChanged();
    }

    /// <summary>Verbindung starten, falls aktiviert und noch nicht laufend.</summary>
    internal void StartTunnelIfEnabled(string id) => StartIfEnabled(id);

    // ---------------- Einzelne Fenster / Prozesse ----------------

    /// <summary>Regel eines Prozesses: Tunnel-ID, "" (= ohne VPN) oder null (= wie das Programm).</summary>
    public string? WindowRuleFor(int pid) => Settings.WindowRules.FirstOrDefault(r => r.Pid == pid)?.TunnelId;

    /// <summary>
    /// Weist einem einzelnen Prozess (z. B. einem von zwei Java-Fenstern) eine eigene Verbindung zu.
    /// value: Tunnel-ID, "" für ohne VPN, null für "wie das Programm".
    /// </summary>
    public void AssignWindow(int pid, string exePath, string title, string? value, bool auto = false)
    {
        Settings.WindowRules.RemoveAll(r => r.Pid == pid);
        long start = value != null ? ProcessStartTicks(pid) : 0;
        // Prozess existiert nicht mehr: Regel bleibt entfernt – trotzdem ApplyRules, sonst behält das Routing
        // die alte Prozessregel (und eine wiederverwendete PID würde sie erben).
        if (value != null && start != 0)
        {
            Settings.WindowRules.Add(new WindowRuleEntry { Pid = pid, StartTimeTicks = start, ExePath = exePath, Title = title, TunnelId = value, Auto = auto });
            if (value.Length > 0)
            {
                var e = Settings.Tunnels.FirstOrDefault(t => t.Id == value);
                if (e != null && !e.Enabled)
                {
                    e.Enabled = true;
                    Engine.SetTunnelEnabled(value, true);
                }
                StartIfEnabled(value);
            }
        }
        ApplyRules();
        Save();
        RaiseChanged();
    }

    /// <summary>Entfernt Regeln von beendeten Prozessen. true, wenn sich etwas geändert hat.</summary>
    public bool PruneWindowRules(bool save = true)
    {
        int removed = Settings.WindowRules.RemoveAll(r => ProcessStartTicks(r.Pid) != r.StartTimeTicks);
        if (removed == 0) return false;
        ApplyRules();
        if (save) Save();
        RaiseChanged();
        return true;
    }

    private static long ProcessStartTicks(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.StartTime.ToUniversalTime().Ticks;
        }
        catch { return 0; }
    }

    public bool KillSwitch
    {
        get => Settings.KillSwitch;
        set
        {
            Settings.KillSwitch = value;
            Engine.KillSwitch = value;
            Save();
            RaiseChanged();
        }
    }

    public void SaveSettings() => Save();

    private void ApplyRules()
    {
        var all = Settings.Rules.Select(r => new KeyValuePair<string, string>(r.ExePath, r.TunnelId)).ToList();
        lock (_tempRules) all.AddRange(_tempRules);
        Engine.SetRules(all);
        Engine.SetPidRules(Settings.WindowRules.Select(r => new KeyValuePair<int, string>(r.Pid, r.TunnelId)));
        _hasProgramRules = all.Count > 0 || Settings.WindowRules.Any(r => r.TunnelId.Length > 0);
        UpdateCapture();
    }

    // ---------------- Port-Regeln (Proxy für Ratio Console) ----------------

    /// <summary>
    /// Leitet einen lokalen Port durch den Tunnel. false, wenn die Paketumleitung nicht mit vollem Filter läuft: dann
    /// bleibt keine neue Regel stehen und der Aufrufer darf nicht verbinden.
    /// </summary>
    public bool AddPortRule(byte protocol, ushort port, string tunnelId)
    {
        lock (_portRuleUsers)
        {
            _portRuleUsers[(protocol, port)] = _portRuleUsers.GetValueOrDefault((protocol, port)) + 1;
            Engine.SetLocalPortRule(protocol, port, tunnelId);
        }
        UpdateCapture();
        if (PortRulesEnforced()) return true;
        RemovePortRule(protocol, port);
        return false;
    }

    /// <summary>Gibt eine Port-Regel frei; sie fällt erst weg, wenn kein Nutzer sie mehr hält.</summary>
    public void RemovePortRule(byte protocol, ushort port)
    {
        lock (_portRuleUsers)
        {
            if (!_portRuleUsers.TryGetValue((protocol, port), out var users)) return;
            if (users > 1)
            {
                _portRuleUsers[(protocol, port)] = users - 1;
                return;
            }
            _portRuleUsers.Remove((protocol, port));
            Engine.RemoveLocalPortRule(protocol, port);
        }
        UpdateCapture();
    }

    private bool PortRulesEnforced()
    {
        lock (_captureLock) return _capture != null && _captureUsable && !_disposed && _capture.IsRunning && !_isRunningDnsOnly;
    }

    /// <summary>DNS-Anfragen von Windows durch diesen Tunnel leiten (null = direkt); schaltet die Umleitung bei Bedarf ein oder aus.</summary>
    public void SetDnsRoute(string? tunnelId, uint dnsServerV4)
    {
        Engine.SetDnsRoute(tunnelId, dnsServerV4);
        ApplyRules();
    }

    /// <summary>
    /// Paketumleitung nur, solange etwas umzuleiten ist: ohne Regeln läuft der PC mit voller Geschwindigkeit.
    /// Wird synchron vor dem Rückkehren von ApplyRules eingeschaltet, damit kein Paket an der Regel vorbeigeht.
    /// Der Bedarf wird unter der Sperre ermittelt, weil auch der Proxy aus anderen Threads Port-Regeln setzt.
    /// </summary>
    private void UpdateCapture()
    {
        bool changed;
        lock (_captureLock)
        {
            var (wanted, dnsOnly) = DetermineCaptureNeed();
            _captureWanted = wanted;
            if (_capture == null || !_captureUsable || _disposed) return;
            string? error;
            if (!wanted) error = StopCapture(_capture);
            else if (_capture.IsRunning) error = SwitchCaptureScope(_capture, dnsOnly);
            else error = StartCapture(_capture, dnsOnly);
            changed = CaptureError != error;
            CaptureError = error;
        }
        if (changed) RaiseChanged();
    }

    /// <summary>Programm- und Port-Regeln brauchen den vollen Filter, ein DNS-Tunnel allein nur den für DNS.</summary>
    private (bool Wanted, bool DnsOnly) DetermineCaptureNeed()
    {
        bool full = _hasProgramRules || Engine.LocalPortRuleCount > 0;
        return (full || Engine.DnsRouteTunnel != null, !full);
    }

    /// <summary>Unter _captureLock. Liefert den neuen Fehlertext; nach Erfolg bleibt der bisherige.</summary>
    private string? SwitchCaptureScope(IPacketCapture capture, bool dnsOnly)
    {
        // Erst den neuen Fang öffnen, dann den alten beenden: kein Paket geht an einer neuen Regel vorbei.
        try
        {
            capture.SetScope(dnsOnly);
            _isRunningDnsOnly = dnsOnly;
            return CaptureError;
        }
        catch (Exception ex)
        {
            return $"Paketumleitung konnte nicht umgestellt werden: {ex.Message}";
        }
    }

    /// <summary>Unter _captureLock. Liefert den neuen Fehlertext (null nach Erfolg).</summary>
    private string? StartCapture(IPacketCapture capture, bool dnsOnly)
    {
        try
        {
            capture.SetScope(dnsOnly);
            capture.Start(Engine);
            _isRunningDnsOnly = dnsOnly;
            return null;
        }
        catch (Exception ex)
        {
            return L.T("controller.captureFailed", ex.Message);
        }
    }

    /// <summary>Unter _captureLock. Nichts mehr umzuleiten → nichts ungeschützt: ein alter Fehler soll nicht stehen bleiben.</summary>
    private static string? StopCapture(IPacketCapture capture)
    {
        if (capture.IsRunning) capture.Stop();
        return null;
    }

    // ---------------- IP prüfen ----------------

    /// <summary>
    /// Ermittelt öffentliche IP und Land einer Verbindung: eine Kopie von curl.exe bekommt eine
    /// eigene Regel für diesen Tunnel und fragt Cloudflares Diagnose-Seite ab.
    /// </summary>
    public async Task<PublicIpInfo> CheckPublicIpAsync(string tunnelId, CancellationToken ct = default)
    {
        if (!CanCheckPublicIp)
            throw new InvalidOperationException(L.T("controller.captureOff"));
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var curl = Path.Combine(Environment.SystemDirectory, "curl.exe");
        if (!File.Exists(curl)) throw new FileNotFoundException(L.T("controller.noCurl"));

        // Nicht %TEMP%: der kann als kurzer 8.3-Pfad (ALEXAN~1) kommen, Windows meldet den Prozess
        // aber mit langem Pfad – dann würde die Regel nicht greifen.
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RatioVPN", "ipcheck");
        Directory.CreateDirectory(dir);
        var exe = Path.Combine(dir, $"ipcheck-{tunnelId}.exe");
        if (!File.Exists(exe) || new FileInfo(exe).Length != new FileInfo(curl).Length) File.Copy(curl, exe, true);

        lock (_tempRules) _tempRules[exe] = tunnelId;
        ApplyRules();
        if (_capture?.IsRunning != true)
        {
            lock (_tempRules) _tempRules.Remove(exe);
            ApplyRules();
            throw new InvalidOperationException(L.T("controller.captureOff"));
        }
        StartIfEnabled(tunnelId);
        try
        {
            var psi = new ProcessStartInfo(exe, "-s -4 --max-time 12 " + CloudflareTrace.Url)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var p = Process.Start(psi)!;
            var output = await p.StandardOutput.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);
            var info = p.ExitCode == 0 && output.Length <= 2000 ? CloudflareTrace.Parse(output) : null;
            return info ?? throw new InvalidOperationException(L.T("controller.noReply"));
        }
        finally
        {
            lock (_tempRules) _tempRules.Remove(exe);
            ApplyRules();
        }
    }

    // ----------------

    private void Save()
    {
        try { _store.Save(Settings); } catch { }
    }

    private void RaiseChanged()
    {
        try { Changed?.Invoke(); } catch { }
    }

    public void Dispose()
    {
        lock (_captureLock)
        {
            _disposed = true;
            _capture?.Stop();
        }
        (_capture as IDisposable)?.Dispose();
        foreach (var t in Tunnels) t.Stop();
        Engine.Dispose();
    }
}
