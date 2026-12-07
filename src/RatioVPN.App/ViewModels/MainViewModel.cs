using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using RatioVPN.Core;
using RatioVPN.Core.Countries;
using RatioVPN.Core.WireGuard;
using RatioVPN.Core.L10n;

namespace RatioVPN.App;

/// <summary>Seiten der Oberfläche.</summary>
public enum Page { Cockpit, Programs, Automatik, Tunnels, Stats, Tips, Settings }

/// <summary>
/// Einstellbare Abhängigkeiten der Oberfläche. Standard = echtes System; das Vorschau-Werkzeug
/// setzt Demo-Werte (kein Autostart-Abfragen, keine IP-Prüfungen, feste Fenster).
/// </summary>
public sealed record ShellOptions(
    Func<IReadOnlyCollection<string>, SystemSnapshot> Scan,
    bool QueryAutostart = true,
    bool EnableIpChecks = true,
    RatioVPN.Core.Stats.StatsStore? Stats = null,
    RatioVPN.Core.Dns.IDnsSystem? DnsSystem = null,
    RatioVPN.Core.Update.UpdateService? Updates = null,
    IDnsQuerySource? DnsQueries = null)
{
    public static ShellOptions Default => new(SystemScanner.Take);
}

public sealed partial class MainViewModel : ObservableObject
{
    private readonly ShellOptions _options;

    private Page _currentPage = Page.Cockpit;
    public Page CurrentPage
    {
        get => _currentPage;
        set
        {
            if (!Set(ref _currentPage, value)) return;
            Raise(nameof(PageTitle));
            Raise(nameof(PageSubtitle));
            if (value == Page.Stats) Stats?.Refresh();
            if (value == Page.Tips) Tips?.Refresh();
        }
    }
    public VpnController Controller { get; }
    public ObservableCollection<ProgramItem> Programs { get; } = new();
    public ObservableCollection<TunnelItem> Tunnels { get; } = new();
    public ObservableCollection<TunnelOption> Options { get; } = new();
    public ObservableCollection<TunnelOption> WindowOptions { get; } = new();
    internal bool SuppressAssign { get; private set; }
    private readonly HashSet<string> _manual = new(StringComparer.OrdinalIgnoreCase);

    private readonly DispatcherTimer _fastTimer;
    /// <summary>Ein gemeinsamer Scan (Fenster + gesuchte Prozesse) alle 2 s für Automatik und Programmliste.</summary>
    private readonly DispatcherTimer _scanTimer;
    private SystemSnapshot? _lastSnapshot;

    public ICommand ToggleTunnelCommand { get; }
    public ICommand RemoveTunnelCommand { get; }
    public ICommand CheckIpCommand { get; }
    public ICommand RemoveRuleCommand { get; }

    private string _search = "";
    public string Search { get => _search; set { if (Set(ref _search, value)) RefreshPrograms(); } }

    private string _banner = "";
    private string _startupBanner = "";
    /// <summary>Probleme beim Start (z. B. Verbindung nicht ladbar) – bleiben bis zum Neustart sichtbar.</summary>
    public string StartupBanner
    {
        get => _startupBanner;
        set { _startupBanner = value ?? ""; UpdateBanner(); }
    }
    public string Banner { get => _banner; private set { if (Set(ref _banner, value)) Raise(nameof(HasBanner)); } }
    private void UpdateBanner() => Banner = BannerText.Compose(_startupBanner, Controller.CaptureError);
    public bool HasBanner => !string.IsNullOrEmpty(_banner);

    private string _summary = "";
    public string Summary { get => _summary; private set => Set(ref _summary, value); }

    public bool HasNoTunnels => Tunnels.Count == 0;

    public bool KillSwitch
    {
        get => Controller.KillSwitch;
        set { Controller.KillSwitch = value; Raise(); foreach (var p in Programs) p.RefreshStatus(); }
    }

    // ---------------- Automatik ----------------

    public AutoPilot AutoPilot { get; }
    /// <summary>Löst die Länderwahl der Programme in konkrete Server auf.</summary>
    public CountryAssigner Countries { get; }
    /// <summary>Wählt den Tunnel für die Namensauflösung von Windows.</summary>
    public RatioVPN.Core.Dns.DnsRoute Dns { get; }
    public CockpitViewModel Cockpit { get; }
    /// <summary>Tipp-Vorschläge (null ohne Quelle für Namensanfragen, z. B. in Tests).</summary>
    public TipSuggester? Suggester { get; }
    public ObservableCollection<SuggestionItem> Suggestions { get; } = new();
    public bool HasSuggestions => Suggestions.Count > 0;
    /// <summary>Meldung „Tipp für …“ (Titel, Text); die App zeigt sie nur, wenn das Fenster nicht aktiv ist.</summary>
    public event Action<string, string>? SuggestionNotify;
    public ICommand ResetDismissedTipsCommand { get; }

    public bool SuggestionsEnabled
    {
        get => Controller.Settings.Suggestions.Enabled;
        set { Controller.SetSuggestionsEnabled(value); Raise(); StepSuggestions(); }
    }

    private string _suggestionsUnavailable = "";
    /// <summary>Grund, warum Vorschläge nicht gehen ("" = alles gut).</summary>
    public string SuggestionsUnavailable
    {
        get => _suggestionsUnavailable;
        set { if (Set(ref _suggestionsUnavailable, value)) Raise(nameof(HasSuggestionsProblem)); }
    }
    public bool HasSuggestionsProblem => _suggestionsUnavailable.Length > 0;
    public RulesViewModel Rules { get; }

    /// <summary>Status für das Symbol im Infobereich (nur bei Änderung).</summary>
    public event Action<TrayStatus, string>? TrayStatusChanged;
    /// <summary>Wichtiges Ereignis als Hinweis zeigen (die App entscheidet, ob das Fenster gerade sichtbar ist).</summary>
    public event Action<string, string>? NotifyRequested;
    private (TrayStatus, string)? _lastTray;

    public bool NotifyImportant
    {
        get => Controller.Settings.Ui.NotifyImportant;
        set { Controller.Settings.Ui.NotifyImportant = value; Controller.SaveSettings(); Raise(); }
    }

    public bool StartMinimized
    {
        get => Controller.Settings.StartMinimized;
        set { Controller.Settings.StartMinimized = value; Controller.SaveSettings(); Raise(); }
    }

    public string VersionText => $"Ratio VPN {AppVersion}";
    /// <summary>Freiwillige Unterstützung: nur dieser eine Knopf unter Einstellungen → Über.</summary>
    public bool SupportVisible => ProjectLinks.SupportConfigured;
    public ICommand SupportCommand { get; } = new RelayCommand(_ => OpenUrl(ProjectLinks.SupportUrl));
    public ICommand OpenLogCommand { get; } = new RelayCommand(_ => OpenPath(App.LogPath));
    public ICommand OpenDataFolderCommand { get; } = new RelayCommand(_ => OpenPath(Path.GetDirectoryName(App.LogPath)!));

    private static void OpenPath(string path)
    {
        try
        {
            if (!File.Exists(path) && !Directory.Exists(path)) return;
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch { }
    }
    public StatsViewModel Stats { get; }
    public TipsViewModel Tips { get; }
    private readonly DispatcherTimer _trafficTimer;
    private readonly Dictionary<string, (long Rx, long Tx)> _lastTraffic = new();
    private readonly System.Diagnostics.Stopwatch _sinceStatsRefresh = System.Diagnostics.Stopwatch.StartNew();

    /// <summary>Datenmenge je Verbindung seit der letzten Probe in die Statistik schreiben (stündlich).</summary>
    private void SampleTraffic()
    {
        if (_options.Stats == null) return;
        foreach (var t in Controller.Tunnels)
        {
            var now = (t.RxBytes, t.TxBytes);
            var last = _lastTraffic.GetValueOrDefault(t.Id);
            _lastTraffic[t.Id] = now;
            long rx = Math.Max(0, now.RxBytes - last.Rx), tx = Math.Max(0, now.TxBytes - last.Tx);
            if (rx + tx >= 64 * 1024) _options.Stats.Add(new RatioVPN.Core.Stats.TrafficSample(DateTime.Now, t.Name, rx, tx));
            else _lastTraffic[t.Id] = last; // Kleinstmengen (Keepalives) sammeln statt einzeln speichern
        }
    }
    /// <summary>Prüft öffentliche IPs (null in der Vorschau).</summary>
    public IpCheckScheduler? IpChecks { get; }
    public ICommand CheckAllIpsCommand { get; }
    private bool _checkingAll;
    public bool CheckingAll { get => _checkingAll; private set { if (Set(ref _checkingAll, value)) Raise(nameof(CheckAllText)); } }
    public string CheckAllText => CheckingAll ? L.T("tunnels.checkingAll") : L.T("tunnels.checkAll");

    private async Task CheckAllIps()
    {
        if (IpChecks == null) return;
        CheckingAll = true;
        try { await IpChecks.CheckAllAsync(); }
        finally
        {
            CheckingAll = false;
            CommandManager.InvalidateRequerySuggested();
            RefreshFast();
        }
    }
    /// <summary>Seitenwechsel aus Knöpfen (Parameter: Seitenname, z. B. "Automatik").</summary>
    public ICommand NavigateCommand { get; }
    private readonly DiscordNotifier _discord;

    public ObservableCollection<string> History { get; } = new();
    public bool HasHistory => History.Count > 0;
    public ICommand TestDiscordCommand { get; }

    public bool AutoPilotEnabled
    {
        get => Controller.Settings.AutoPilot.Enabled;
        set { Controller.Settings.AutoPilot.Enabled = value; Controller.SaveSettings(); Raise(); }
    }

    /// <summary>Nach so vielen Sekunden ohne Antwort gilt eine Verbindung als ausgefallen (10–300).</summary>
    public int FailAfterSeconds
    {
        get => Controller.Settings.AutoPilot.FailAfterSeconds;
        set
        {
            Controller.Settings.AutoPilot.FailAfterSeconds = Math.Clamp(value, 10, 300);
            Controller.SaveSettings();
            Raise();
        }
    }

    public string DiscordWebhook
    {
        get => Controller.Settings.AutoPilot.DiscordWebhookUrl;
        set
        {
            var url = (value ?? "").Trim();
            Controller.Settings.AutoPilot.DiscordWebhookUrl = url;
            Controller.SaveSettings();
            DiscordStatus = url.Length == 0 || DiscordNotifier.IsValidUrl(url) ? "" : L.T("auto.webhookInvalid");
            Raise();
        }
    }

    private string _discordStatus = "";
    public string DiscordStatus { get => _discordStatus; private set => Set(ref _discordStatus, value); }

    private async Task TestDiscord()
    {
        DiscordStatus = L.T("auto.webhookSending");
        DiscordStatus = await _discord.SendNowAsync("✅ " + L.T("auto.webhookTestMessage", Environment.MachineName))
                        ?? L.T("auto.webhookSent");
    }

    /// <summary>Ein Durchlauf: aufräumen, scannen, Automatik, Programmliste.</summary>
    internal void RunAutoPilot()
    {
        try
        {
            Controller.PruneWindowRules();
            Controller.RetryCapture();
            _lastSnapshot = _options.Scan(AutoPilot.ProcessExeNames);
            Countries.Step(); // Länderwahl der Programme zuerst – die Automatik weicht deren Servern aus
            AutoPilot.Step(_lastSnapshot);
            Dns.Step();
            StepSuggestions();
            IpChecks?.Tick();
            Rules.Refresh(_lastSnapshot);
        }
        catch (Exception ex)
        {
            App.Log("Automatik: " + ex);
        }
        RefreshPrograms();
    }

    private void StepSuggestions()
    {
        if (Suggester == null) return;
        // Mehrere Treffer in einem Durchlauf: nur die neueste Meldung zeigen (Sprechblasen ersetzen sich sonst).
        if (Suggester.Step().LastOrDefault() is { } s)
            SuggestionNotify?.Invoke(TipSuggester.NotifyTitle(s), TipSuggester.NotifyText(s));
    }

    private void RefreshSuggestions()
    {
        var d = Application.Current?.Dispatcher;
        if (d != null && !d.CheckAccess()) { d.BeginInvoke(new Action(RefreshSuggestions)); return; }
        if (Suggester == null) return;
        Suggestions.Clear();
        foreach (var s in Suggester.Cards) Suggestions.Add(new SuggestionItem(s, Suggester));
        Raise(nameof(HasSuggestions));
    }

    /// <summary>Heimatland: Windows-Einstellung „Land oder Region“, sonst die Region des Formats.</summary>
    private static string HomeCountry()
    {
        try
        {
            var sb = new System.Text.StringBuilder(16);
            if (GetUserDefaultGeoName(sb, sb.Capacity) > 0 && sb.Length == 2 && char.IsLetter(sb[0]) && char.IsLetter(sb[1]))
                return sb.ToString().ToUpperInvariant();
        }
        catch { /* älteres Windows: Funktion fehlt */ }
        try { return System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName; }
        catch { return ""; }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int GetUserDefaultGeoName(System.Text.StringBuilder geoName, int geoNameCount);

    private void OnAutoPilotEvent(AutoPilotEvent e)
    {
        if (e.Important) _discord.Post(e.Message);
        Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
        {
            History.Insert(0, $"{e.Time:dd.MM. HH:mm:ss}   {e.Message}");
            Cockpit.AddEvent(e);
            _options.Stats?.Add(new RatioVPN.Core.Stats.StatEvent(e.Time, e.Kind, e.TunnelName, null, e.Message));
            if (e.Important && NotifyImportant) NotifyRequested?.Invoke(L.T("notify.autoTitle"), e.Message);
            while (History.Count > 40) History.RemoveAt(History.Count - 1);
            Raise(nameof(HasHistory));
        }));
        App.Log("Automatik: " + e.Message);
    }

    public bool MinimizeToTray
    {
        get => Controller.Settings.MinimizeToTray;
        set { Controller.Settings.MinimizeToTray = value; Controller.SaveSettings(); Raise(); }
    }

    private bool _autostart;
    public bool Autostart
    {
        get => _autostart;
        set
        {
            if (_autostart == value) return;
            if (AutostartTask.Set(value)) { _autostart = value; }
            else MessageBox.Show(L.T("settings.autostartFailed"), "Ratio VPN", MessageBoxButton.OK, MessageBoxImage.Warning);
            Raise();
        }
    }

    public MainViewModel(VpnController controller, ShellOptions? options = null)
    {
        _options = options ?? ShellOptions.Default;
        Controller = controller;
        AutoPilot = new AutoPilot(controller);
        Countries = new CountryAssigner(controller, AutoPilot);
        Dns = new RatioVPN.Core.Dns.DnsRoute(controller, AutoPilot, _options.DnsSystem ?? new RatioVPN.Core.Windows.WindowsDnsSystem());
        Cockpit = new CockpitViewModel(this);
        Rules = new RulesViewModel(this);
        Stats = new StatsViewModel(_options.Stats);
        Tips = new TipsViewModel(this);
        if (_options.DnsQueries != null)
        {
            Suggester = new TipSuggester(controller, AutoPilot, controller.Lookup, _options.DnsQueries, () => DateTime.Now,
                HomeCountry(), Environment.ProcessId);
            Suggester.CardsChanged += RefreshSuggestions;
        }
        ResetDismissedTipsCommand = new RelayCommand(_ => Suggester?.ResetDismissed(), _ => Controller.Settings.Suggestions.DismissedTips.Count > 0);
        NavigateCommand = new RelayCommand(p =>
        {
            if (p is Page page) CurrentPage = page;
            else if (p is string name && Enum.TryParse<Page>(name, out var parsed)) CurrentPage = parsed;
        });
        _discord = new DiscordNotifier(() => Controller.Settings.AutoPilot.DiscordWebhookUrl);
        TestDiscordCommand = new RelayCommand(async _ => await TestDiscord());
        AutoPilot.EventRaised += OnAutoPilotEvent;
        ToggleTunnelCommand =new RelayCommand(p => { if (p is TunnelItem t) { Controller.SetTunnelEnabled(t.Id, !t.Enabled); RefreshFast(); } });
        RemoveTunnelCommand = new RelayCommand(p => RemoveTunnel(p as TunnelItem));
        CheckIpCommand = new RelayCommand(async p => await CheckIp(p as TunnelItem), p => p is TunnelItem t && !t.CheckingIp);
        RemoveRuleCommand = new RelayCommand(p => { if (p is ProgramItem pi) pi.TunnelId = ""; });
        IpChecks = _options.EnableIpChecks
            ? new IpCheckScheduler(controller, AutoPilot, (id, ct) => Controller.CheckPublicIpAsync(id, ct),
                canCheck: () => Controller.CanCheckPublicIp)
            : null;
        CheckAllIpsCommand = new RelayCommand(async _ => await CheckAllIps(), _ => IpChecks != null && !CheckingAll);

        _autostart = _options.QueryAutostart && AutostartTask.IsEnabled();

        Controller.Changed += () => Application.Current?.Dispatcher.BeginInvoke(new Action(RefreshFast));

        RebuildTunnels();
        RefreshPrograms();

        _fastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _fastTimer.Tick += (_, _) => RefreshFast();
        _fastTimer.Start();
        _trafficTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromHours(1) };
        _trafficTimer.Tick += (_, _) => SampleTraffic();
        _trafficTimer.Start();
        _scanTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
        _scanTimer.Tick += (_, _) => RunAutoPilot();
        _scanTimer.Start();
        InitShell();
    }

    // ---------------- Verbindungen ----------------

    public void RebuildTunnels()
    {
        Tunnels.Clear();
        foreach (var t in Controller.Tunnels) Tunnels.Add(new TunnelItem(this, t));
        Raise(nameof(HasNoTunnels));
        RefreshOptions();
        RefreshDnsChoices();
    }

    /// <summary>Baut die Auswahlliste neu auf, ohne Zuordnungen zu verlieren.</summary>
    public void RefreshOptions()
    {
        SuppressAssign = true;
        try
        {
            var wanted = new List<(string? Id, string Name)> { ("", L.T("option.direct")) };
            wanted.AddRange(CountryOptionList());
            wanted.AddRange(Controller.Tunnels.Select(t => ((string?)t.Id, t.Name)));

            for (int i = Options.Count - 1; i >= 0; i--)
                if (!wanted.Any(w => w.Id == Options[i].Id)) Options.RemoveAt(i);
            for (int i = 0; i < wanted.Count; i++)
            {
                var existing = Options.FirstOrDefault(o => o.Id == wanted[i].Id);
                if (existing == null) Options.Insert(Math.Min(i, Options.Count), new TunnelOption(wanted[i].Id, wanted[i].Name));
                else existing.Name = wanted[i].Name;
            }
            var wantedW = new List<(string? Id, string Name)>
            {
                (WindowItem.Inherit, L.T("option.inherit")),
                ("", L.T("option.direct")),
                (RatioVPN.Core.Routing.RoutingEngine.BlockRule, L.T("option.blocked")),
            };
            wantedW.AddRange(Controller.Tunnels.Select(t => ((string?)t.Id, t.Name)));
            for (int i = WindowOptions.Count - 1; i >= 0; i--)
                if (!wantedW.Any(w => w.Id == WindowOptions[i].Id)) WindowOptions.RemoveAt(i);
            for (int i = 0; i < wantedW.Count; i++)
            {
                var existing = WindowOptions.FirstOrDefault(o => o.Id == wantedW[i].Id);
                if (existing == null) WindowOptions.Insert(Math.Min(i, WindowOptions.Count), new TunnelOption(wantedW[i].Id, wantedW[i].Name));
                else existing.Name = wantedW[i].Name;
            }

            foreach (var p in Programs)
            {
                p.SetTunnelSilently(ProgramValue(p.ExePath));
                foreach (var w in p.Windows) w.SetValueSilently(Controller.WindowRuleFor(w.Pid));
            }
        }
        finally { SuppressAssign = false; }
    }

    public void ImportFiles(IEnumerable<string> paths)
    {
        var errors = new List<string>();
        int ok = 0;
        foreach (var path in paths)
        {
            try
            {
                if (new FileInfo(path).Length > 64 * 1024) throw new FormatException(L.T("tunnels.fileTooBig"));
                Controller.ImportConfig(Path.GetFileName(path), File.ReadAllText(path));
                ok++;
            }
            catch (Exception ex)
            {
                errors.Add($"{Path.GetFileName(path)}: {ex.Message}");
            }
        }
        RebuildTunnels();
        if (errors.Count > 0)
            MessageBox.Show((ok > 0 ? L.T("tunnels.imported", ok) + "\n\n" : "") + L.T("tunnels.notImported") + "\n" + string.Join("\n", errors),
                "Ratio VPN", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void RemoveTunnel(TunnelItem? t)
    {
        if (t == null) return;
        var r = MessageBox.Show(L.T("tunnels.removeConfirm", t.Name),
            "Ratio VPN", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (r != MessageBoxResult.Yes) return;
        Controller.RemoveTunnel(t.Id);
        RebuildTunnels();
    }

    private async Task CheckIp(TunnelItem? t)
    {
        if (t == null) return;
        t.CheckingIp = true;
        t.IpError = "";
        t.Refresh();
        try
        {
            if (!Controller.IsEnabled(t.Id)) Controller.SetTunnelEnabled(t.Id, true);
            if (IpChecks != null)
            {
                var error = await IpChecks.CheckOneAsync(t.Id);
                if (error != null) t.IpError = error;
            }
            else
            {
                var info = await Controller.CheckPublicIpAsync(t.Id);
                AutoPilot.ReportPublicIp(t.Id, info.Ip, info.Country); // speichern + Land bestätigen + Doppel-IP prüfen
            }
        }
        catch (Exception ex)
        {
            t.IpError = ex.Message;
        }
        finally
        {
            t.CheckingIp = false;
            t.Refresh();
            CommandManager.InvalidateRequerySuggested();
        }
    }

    // ---------------- Programme ----------------

    public (Brush, string) StatusFor(string? tunnelId)
    {
        if (tunnelId == null) return (Palette.Gray, L.T("status.direct"));
        if (tunnelId == RatioVPN.Core.Routing.RoutingEngine.BlockRule) return (Palette.Red, L.T("status.blockedWaiting"));
        var t = Controller.GetTunnel(tunnelId);
        if (t == null) return (Palette.Gray, L.T("status.direct"));
        if (!Controller.IsEnabled(tunnelId))
            return (Palette.Red, Controller.KillSwitch ? L.T("status.blocked") : L.T("status.directOff"));
        return t.State switch
        {
            TunnelState.Connected => (Palette.Green, L.T("status.protected")),
            TunnelState.Connecting => (Palette.Amber, L.T("status.connecting")),
            TunnelState.Error => (Palette.Red, L.T("status.error")),
            _ => (Palette.Amber, L.T("status.starting")),
        };
    }

    internal void AssignWindow(WindowItem w)
    {
        string? value = w.Value == WindowItem.Inherit ? null : w.Value;
        Controller.AssignWindow(w.Pid, w.ExePath, w.Title, value);
        foreach (var t in Tunnels) t.Refresh();
    }

    internal void Assign(ProgramItem p)
    {
        if (p.TunnelId is { } v && v.StartsWith(CountryPrefix, StringComparison.Ordinal))
        {
            Controller.AssignProgramCountry(p.ExePath, p.Name, v[CountryPrefix.Length..]);
            try { Countries.Step(); } catch (Exception ex) { App.Log("Länderwahl: " + ex); }
        }
        else Controller.AssignProgram(p.ExePath, p.Name, p.TunnelId);
        foreach (var t in Tunnels) t.Refresh();
    }

    /// <summary>Auswahlwert für ein Land in der Programmliste (nur in der Oberfläche).</summary>
    internal const string CountryPrefix = "@";

    /// <summary>Wert der Auswahl eines Programms: "@IN" bei Länderwahl, sonst die Tunnel-ID.</summary>
    internal string? ProgramValue(string exePath)
    {
        var country = Controller.CountryFor(exePath);
        return country.Length > 0 ? CountryPrefix + country : Controller.TunnelFor(exePath);
    }

    /// <summary>
    /// Länder für die Programmliste: jedes Land, für das es eine Verbindung mit bekanntem Land gibt, und jedes Land,
    /// das ein Programm gerade gewählt hat (sonst wäre die Auswahl leer).
    /// </summary>
    private List<(string? Id, string Name)> CountryOptionList()
    {
        var book = AutoPilot.Countries;
        var byCountry = Controller.Tunnels.GroupBy(t => book.EffectiveCountry(t.Id)).Where(g => g.Key.Length > 0)
            .ToDictionary(g => g.Key, g => g.ToList());
        foreach (var r in Controller.Settings.Rules.Where(r => r.Country.Length > 0))
            if (!byCountry.ContainsKey(r.Country)) byCountry[r.Country] = new();
        return byCountry
            .OrderBy(kv => CountryNames.Name(kv.Key), StringComparer.CurrentCulture)
            .Select(kv =>
            {
                int ready = kv.Value.Count(t => book.IsUsable(t.Id, kv.Key) && AutoPilot.IsReady(t.Id));
                return ((string?)(CountryPrefix + kv.Key), kv.Value.Count == 0
                    ? L.T("country.optionNone", CountryNames.Label(kv.Key))
                    : L.T("country.optionReady", CountryNames.Label(kv.Key), ready));
            })
            .ToList();
    }

    /// <summary>Anzahl bereiter Server je Land aktuell halten; neues/entferntes Land → Liste neu aufbauen.</summary>
    private void RefreshCountryOptions()
    {
        var list = CountryOptionList();
        var current = Options.Where(o => o.Id?.StartsWith(CountryPrefix, StringComparison.Ordinal) == true).ToList();
        if (!list.Select(x => x.Id).SequenceEqual(current.Select(o => o.Id)))
        {
            RefreshOptions();
            return;
        }
        for (int i = 0; i < list.Count; i++) current[i].Name = list[i].Name;
    }

    /// <summary>Auswahl „Land“ einer Verbindung: automatisch oder ein bestimmtes Land.</summary>
    public IReadOnlyList<TunnelOption> CountryChoices { get; } =
        new[] { new TunnelOption("", L.T("country.detectAuto")) }
            .Concat(CountryNames.All.Select(c => new TunnelOption(c, CountryNames.Label(c)))).ToList();

    /// <summary>Auswahl „Namensauflösung (DNS) durch das VPN“: Automatisch, Aus oder ein bestimmter Tunnel.</summary>
    public ObservableCollection<TunnelOption> DnsChoices { get; } = new();

    public string DnsMode
    {
        get => Controller.Settings.DnsMode;
        set
        {
            if (value == null || value == Controller.Settings.DnsMode) return;
            Controller.SetDnsMode(value);
            Raise();
        }
    }

    private void RefreshDnsChoices()
    {
        var wanted = new List<(string Id, string Name)> { ("auto", L.T("dns.modeAuto")), ("off", L.T("dns.modeOff")) };
        wanted.AddRange(Controller.Tunnels.Select(t => (t.Id, t.Name)));
        if (DnsChoices.Select(o => (o.Id, o.Name)).SequenceEqual(wanted.Select(w => ((string?)w.Id, w.Name)))) return;
        DnsChoices.Clear();
        foreach (var (id, name) in wanted) DnsChoices.Add(new TunnelOption(id, name));
        Raise(nameof(DnsMode));
    }

    /// <summary>Auswahl „Land“ einer Automatik-Regel.</summary>
    public IReadOnlyList<TunnelOption> RuleCountryChoices { get; } =
        new[] { new TunnelOption("", L.T("country.all")) }
            .Concat(CountryNames.All.Select(c => new TunnelOption(c, CountryNames.Label(c)))).ToList();

    public void AddProgramManually(string exePath)
    {
        _manual.Add(exePath);
        var existing = Programs.FirstOrDefault(p => string.Equals(p.ExePath, exePath, StringComparison.OrdinalIgnoreCase));
        if (existing != null) return;
        var item = new ProgramItem(this, exePath, WindowEnumerator.FriendlyName(exePath)) { IsOpen = false, Manual = true };
        Programs.Add(item);
        SortPrograms();
    }

    public void RefreshPrograms()
    {
        List<OpenWindow> windows;
        try { windows = (_lastSnapshot ?? _options.Scan(Array.Empty<string>())).Windows.Select(w => new OpenWindow(w.Pid, w.ExePath, w.Title)).ToList(); }
        catch { return; }

        // Pro Programm (exe) ein Eintrag; Fenstertitel des ersten Fensters anzeigen
        var byExe = windows.GroupBy(w => w.ExePath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count() > 1 ? L.T("programs.moreWindows", g.First().Title, g.Count() - 1) : g.First().Title, StringComparer.OrdinalIgnoreCase);

        var ruled = Controller.Settings.Rules.ToDictionary(r => r.ExePath, r => r, StringComparer.OrdinalIgnoreCase);
        var wantedPaths = new HashSet<string>(byExe.Keys, StringComparer.OrdinalIgnoreCase);
        foreach (var r in ruled.Keys) wantedPaths.Add(r);

        // manuell hinzugefügte (noch ohne Regel) behalten
        foreach (var m in _manual) wantedPaths.Add(m);

        var filter = _search.Trim();
        if (filter.Length > 0)
            wantedPaths.RemoveWhere(path =>
            {
                var name = Programs.FirstOrDefault(p => string.Equals(p.ExePath, path, StringComparison.OrdinalIgnoreCase))?.Name ?? Path.GetFileName(path);
                byExe.TryGetValue(path, out var title);
                return !(name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                         || path.Contains(filter, StringComparison.OrdinalIgnoreCase)
                         || (title?.Contains(filter, StringComparison.OrdinalIgnoreCase) ?? false));
            });

        SuppressAssign = true;
        try
        {
            for (int i = Programs.Count - 1; i >= 0; i--)
                if (!wantedPaths.Contains(Programs[i].ExePath)) Programs.RemoveAt(i);

            foreach (var path in wantedPaths)
            {
                var item = Programs.FirstOrDefault(p => string.Equals(p.ExePath, path, StringComparison.OrdinalIgnoreCase));
                if (item == null)
                {
                    var name = ruled.TryGetValue(path, out var rule) && !string.IsNullOrEmpty(rule.DisplayName) ? rule.DisplayName : WindowEnumerator.FriendlyName(path);
                    item = new ProgramItem(this, path, name) { Manual = _manual.Contains(path) };
                    Programs.Add(item);
                }
                bool open = byExe.TryGetValue(path, out var title);
                item.WindowTitle = title ?? "";
                item.IsOpen = open;
                item.SetTunnelSilently(ProgramValue(path));
                SyncWindows(item, windows);
            }
            SortPrograms();
        }
        finally { SuppressAssign = false; }
    }

    /// <summary>
    /// Zeigt einzelne Fenster als Unterzeilen, wenn ein Programm mit mehreren eigenen Prozessen
    /// offen ist (z. B. zwei Java-Instanzen) oder ein Fenster schon eine eigene Regel hat.
    /// </summary>
    private void SyncWindows(ProgramItem item, List<OpenWindow> windows)
    {
        var procs = windows.Where(w => string.Equals(w.ExePath, item.ExePath, StringComparison.OrdinalIgnoreCase))
            .GroupBy(w => w.Pid)
            .Select(g => (Pid: g.Key, Title: g.Count() > 1 ? $"{g.First().Title}  (+{g.Count() - 1})" : g.First().Title))
            .OrderBy(x => x.Pid)
            .ToList();
        item.SharedWindowCount = procs.Count == 1
            ? windows.Count(w => w.Pid == procs[0].Pid)
            : 0;
        bool anyRule = procs.Any(p => Controller.WindowRuleFor(p.Pid) != null);
        if (procs.Count < 2 && !anyRule) procs.Clear();

        for (int i = item.Windows.Count - 1; i >= 0; i--)
            if (!procs.Any(p => p.Pid == item.Windows[i].Pid)) item.Windows.RemoveAt(i);
        foreach (var (pid, title) in procs)
        {
            var w = item.Windows.FirstOrDefault(x => x.Pid == pid);
            if (w == null)
            {
                w = new WindowItem(this, item, pid);
                item.Windows.Add(w);
            }
            w.Title = title;
            w.SetValueSilently(Controller.WindowRuleFor(pid));
        }
        item.HasWindows = item.Windows.Count > 0;
        item.Raise(nameof(ProgramItem.Subtitle));
    }

    private void SortPrograms()
    {
        var sorted = Programs.OrderBy(p => p.HasTunnel || p.Windows.Any(w => w.Value != WindowItem.Inherit) ? 0 : 1).ThenBy(p => p.IsOpen ? 0 : 1)
            .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        for (int i = 0; i < sorted.Count; i++)
        {
            int cur = Programs.IndexOf(sorted[i]);
            if (cur != i) Programs.Move(cur, i);
        }
    }

    // ---------------- Laufende Aktualisierung ----------------

    internal void RefreshFast()
    {
        if (Tunnels.Count != Controller.Tunnels.Count) RebuildTunnels();
        foreach (var t in Tunnels) t.Refresh();
        RefreshCountryOptions();
        foreach (var p in Programs) p.RefreshStatus();

        int connected = Tunnels.Count(t => t.Enabled && t.Tunnel.State == TunnelState.Connected);
        int assigned = Controller.Settings.Rules.Count;
        Summary = Tunnels.Count == 0
            ? L.T("shell.noTunnels")
            : L.T("shell.summary", connected, Tunnels.Count, assigned);
        UpdateShellStatus(connected);
        Cockpit.Refresh(_lastSnapshot);

        // Fehler beim späteren Einschalten der Paketumleitung sichtbar machen (nie still schlucken),
        // ohne die Probleme beim Start zu überschreiben
        UpdateBanner();
        if (CurrentPage == Page.Stats && _sinceStatsRefresh.Elapsed > TimeSpan.FromSeconds(60))
        {
            _sinceStatsRefresh.Restart();
            Stats.Refresh();
        }
    }

    // ---------------- Kopf / Seitenleiste ----------------

    private string _statusTitle = "", _statusSubtitle = "";
    private Brush _statusBrush = Palette.Gray, _statusSoftBrush = Palette.GraySoft;
    private bool _statusPulsing;
    private int _protectedCount, _connectedCount;
    private string? _reportedCaptureError;
    public string StatusTitle { get => _statusTitle; private set => Set(ref _statusTitle, value); }
    public string StatusSubtitle { get => _statusSubtitle; private set => Set(ref _statusSubtitle, value); }
    public Brush StatusBrush { get => _statusBrush; private set => Set(ref _statusBrush, value); }
    public Brush StatusSoftBrush { get => _statusSoftBrush; private set => Set(ref _statusSoftBrush, value); }
    public bool StatusPulsing { get => _statusPulsing; private set => Set(ref _statusPulsing, value); }
    /// <summary>Programme/Fenster, die gerade über eine Verbindung laufen.</summary>
    public int ProtectedCount { get => _protectedCount; private set => Set(ref _protectedCount, value); }
    public int ConnectedCount { get => _connectedCount; private set => Set(ref _connectedCount, value); }

    public string PageTitle => ShowWelcome ? L.T("welcome.title") : CurrentPage switch
    {
        Page.Cockpit => L.T("nav.cockpit"),
        Page.Programs => L.T("nav.programs"),
        Page.Automatik => L.T("nav.auto"),
        Page.Tunnels => L.T("nav.tunnels"),
        Page.Stats => L.T("nav.stats"),
        Page.Tips => L.T("nav.tips"),
        _ => L.T("nav.settings"),
    };

    public string PageSubtitle => ShowWelcome ? L.T("welcome.intro") : CurrentPage switch
    {
        Page.Cockpit => L.T("page.cockpit"),
        Page.Programs => L.T("page.programs"),
        Page.Automatik => L.T("page.auto"),
        Page.Tunnels => L.T("page.tunnels", Tunnels.Count, ConnectedCount),
        Page.Stats => L.T("page.stats"),
        Page.Tips => L.T("page.tips"),
        _ => L.T("page.settings"),
    };

    private void UpdateShellStatus(int connected)
    {
        ConnectedCount = connected;
        var instances = AutoPilot.Instances;
        int onTunnel = instances.Count(i => i.TunnelId is { Length: > 1 } id && Controller.GetTunnel(id) != null);
        int blocked = instances.Count(i => i.TunnelId == RatioVPN.Core.Routing.RoutingEngine.BlockRule);
        int failing = instances.Count(i => i.TunnelId is { Length: > 1 } id && AutoPilot.IsFailed(id));
        ProtectedCount = onTunnel + Controller.Settings.Rules.Count;
        int reserves = Controller.Tunnels.Count(t => AutoPilot.IsReady(t.Id) && instances.All(i => i.TunnelId != t.Id)
                                                       && Controller.Settings.Rules.All(r => r.TunnelId != t.Id));
        bool connecting = Controller.Tunnels.Any(t => Controller.IsEnabled(t.Id) && t.State == TunnelState.Connecting);

        var captureError = Controller.CaptureError;
        if (captureError != null && captureError != _reportedCaptureError)
        {
            _reportedCaptureError = captureError;
            App.Log(captureError);
            _discord.Post("⚠️ " + captureError);
            NotifyRequested?.Invoke(L.T("notify.unprotectedTitle"), captureError);
        }
        else if (captureError == null) _reportedCaptureError = null;

        TrayStatus trayStatus;
        (StatusTitle, StatusBrush, StatusSoftBrush, trayStatus) =
            Tunnels.Count == 0 ? (L.T("status.setup"), Palette.Gray, Palette.GraySoft, TrayStatus.Idle)
            : captureError != null && (ProtectedCount > 0 || instances.Count > 0) ? (L.T("status.unprotected"), Palette.Red, Palette.RedSoft, TrayStatus.Error)
            : AutoPilot.InternetDown ? (L.T("status.internetDown"), Palette.Red, Palette.RedSoft, TrayStatus.Error)
            : blocked + failing > 0 ? (L.T("status.attention"), Palette.Amber, Palette.AmberSoft, TrayStatus.Warning)
            : ProtectedCount > 0 ? (L.T("status.protected"), Palette.Green, Palette.GreenSoft, TrayStatus.Ok)
            : (L.T("status.ready"), Palette.Accent, Palette.AccentSoft, TrayStatus.Idle);
        StatusPulsing = connecting || blocked > 0;
        var tray = (trayStatus, L.T("tray.tooltip", StatusTitle, ProtectedCount, connected, Tunnels.Count));
        if (_lastTray != tray)
        {
            _lastTray = tray;
            TrayStatusChanged?.Invoke(tray.Item1, tray.Item2);
        }
        StatusSubtitle = Tunnels.Count == 0
            ? L.T("shell.importHint")
            : reserves == 1 ? L.T("shell.protectedSpare", ProtectedCount) : L.T("shell.protectedSpares", ProtectedCount, reserves);
        Raise(nameof(PageSubtitle));
    }

    public void Stop()
    {
        _fastTimer.Stop();
        _scanTimer.Stop();
        _trafficTimer.Stop();
        StopShell();
        SampleTraffic();
        _discord.Dispose();
    }
}
