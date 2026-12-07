using RatioVPN.Core.L10n;
using RatioVPN.Core.Routing;
using RatioVPN.Core.Settings;

namespace RatioVPN.Core.Countries;

/// <summary>
/// Löst die Länderwahl von Programmen in einen konkreten Server auf (läuft jeden Takt vor der Automatik, auch wenn
/// diese aus ist). Nur bestätigte Server des Landes; nie einer, den eine Fensterregel belegt; fällt der Server aus,
/// wird innerhalb des Landes gewechselt. Gibt es keinen, wird blockiert – nie die echte IP, nie ein anderes Land.
/// </summary>
public sealed class CountryAssigner
{
    private const string Block = RoutingEngine.BlockRule;
    private readonly VpnController _c;
    private readonly AutoPilot _ap;
    private readonly Dictionary<string, string> _status = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _lastNotice = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

    public CountryAssigner(VpnController controller, AutoPilot autoPilot)
    {
        _c = controller;
        _ap = autoPilot;
    }

    /// <summary>Statuszeile für die Programmliste, z. B. „über IN-1“ oder „blockiert – kein Server in Indien frei“.</summary>
    public string? StatusFor(string exePath)
    {
        lock (_lock) return _status.GetValueOrDefault(exePath);
    }

    public void Step()
    {
        var rules = _c.Settings.Rules.Where(r => r.Country.Length > 0).ToList();
        lock (_lock)
        {
            foreach (var k in _status.Keys.Where(k => !rules.Any(r => string.Equals(r.ExePath, k, StringComparison.OrdinalIgnoreCase))).ToList())
            {
                _status.Remove(k);
                _lastNotice.Remove(k);
            }
        }
        if (rules.Count == 0) return;

        var byWindows = OccupiedByWindows();
        foreach (var rule in rules)
        {
            var country = rule.Country;
            var land = CountryNames.Name(country);
            var cur = rule.TunnelId;
            bool hadServer = cur != Block && _c.GetTunnel(cur) != null;

            if (_ap.InternetDown)
            {
                SetStatus(rule.ExePath, hadServer ? L.T("country.viaOffline", TunnelName(cur)) : L.T("country.blockedOffline"));
                continue;
            }

            if (hadServer && _ap.Countries.IsUsable(cur, country) && !_ap.IsFailed(cur) && !byWindows.ContainsKey(cur))
            {
                SetStatus(rule.ExePath, L.T("country.via", TunnelName(cur)));
                Notice(rule, "ok:" + cur, null);
                continue;
            }

            // Ausgefallenen Server nur behalten, solange er aktiviert ist: ein getrennter ließe ohne Kill-Switch die echte IP durch.
            bool curFailed = hadServer && _c.IsEnabled(cur) && _ap.Countries.IsUsable(cur, country) && _ap.IsFailed(cur) && !byWindows.ContainsKey(cur);
            var ofCountry = _c.Tunnels.Where(t => _ap.Countries.IsUsable(t.Id, country) && t.Id != cur).ToList();
            var candidates = ofCountry.Where(t => _ap.IsReady(t.Id) && !byWindows.ContainsKey(t.Id)).ToList();
            if (curFailed) candidates = candidates.Where(t => t.SinceLastReceive < AutoPilot.FreshFor).ToList();

            var shared = _c.Settings.Rules.Where(r => r != rule && r.Country == country && r.TunnelId != Block)
                .Select(r => r.TunnelId).ToHashSet();
            var pick = candidates
                .OrderBy(t => shared.Contains(t.Id) ? 0 : 1)
                .ThenBy(t => _ap.FailuresLast24h(t.Id) switch { 0 => 0, <= 2 => 1, _ => 2 })
                .ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();

            if (pick != null)
            {
                _c.SetProgramTunnel(rule.ExePath, pick.Id);
                SetStatus(rule.ExePath, L.T("country.via", pick.Name));
                if (curFailed)
                    Notice(rule, "ok:" + pick.Id, () => _ap.Raise(L.T("country.eventSwitched", rule.DisplayName, TunnelName(cur), pick.Name, land),
                        true, AutoPilotEventKind.Switched, pick.Id));
                else
                    Notice(rule, "ok:" + pick.Id, () => _ap.Raise(L.T("country.eventAssigned", rule.DisplayName, land, pick.Name),
                        false, AutoPilotEventKind.Assigned, pick.Id));
                continue;
            }

            if (curFailed)
            {
                // Ausgefallenen Server behalten (kein Internet, keine echte IP), bis ein anderer des Landes antwortet.
                SetStatus(rule.ExePath, L.T("country.waiting", TunnelName(cur), land));
                continue;
            }

            // Server des Landes hochfahren (auch gemerkte, unbestätigte – die Prüfung bestätigt sie dann).
            foreach (var t in _c.Tunnels.Where(t => !t.IsRunning && _ap.Countries.EffectiveCountry(t.Id) == country))
                _c.StartTunnelIfEnabled(t.Id);

            _c.SetProgramTunnel(rule.ExePath, Block);
            var holders = ofCountry.Where(t => byWindows.ContainsKey(t.Id)).SelectMany(t => byWindows[t.Id]).Distinct().ToList();
            bool pending = _c.Tunnels.Any(t => _ap.Countries.EffectiveCountry(t.Id) == country && !_ap.Countries.IsUsable(t.Id, country));
            string status;
            if (holders.Count > 0)
                status = L.T("country.blockedHeld", land, string.Join(", ", holders));
            else if (pending)
                status = L.T("country.blockedChecking", land);
            else
                status = L.T("country.blockedNone", land);
            SetStatus(rule.ExePath, status);
            if (!pending || holders.Count > 0)
                Notice(rule, "blocked", () => _ap.Raise(holders.Count > 0
                        ? L.T("country.eventBlockedHeld", rule.DisplayName, land, string.Join(", ", holders))
                        : L.T("country.eventBlocked", rule.DisplayName, land), true, AutoPilotEventKind.Blocked));
        }
    }

    /// <summary>Server, die eine Fensterregel belegt (samt Servern mit derselben öffentlichen IP) → Beschriftung der Belegenden.</summary>
    private Dictionary<string, List<string>> OccupiedByWindows()
    {
        var result = new Dictionary<string, List<string>>();
        var tunnels = _c.Settings.Tunnels;
        foreach (var w in _c.Settings.WindowRules.Where(w => w.TunnelId.Length > 0 && w.TunnelId != Block))
        {
            var label = w.Title.Length > 0 ? (w.Title.Length > 30 ? w.Title[..30] + "…" : w.Title) : Path.GetFileName(w.ExePath);
            label = $"{label} ({w.Pid})";
            var ip = tunnels.FirstOrDefault(t => t.Id == w.TunnelId)?.LastPublicIp ?? "";
            foreach (var t in tunnels.Where(t => t.Id == w.TunnelId || (ip.Length > 0 && t.LastPublicIp == ip)))
            {
                if (!result.TryGetValue(t.Id, out var list)) result[t.Id] = list = new();
                list.Add(label);
            }
        }
        return result;
    }

    private string TunnelName(string id) => _c.GetTunnel(id)?.Name ?? L.T("autopilot.deletedTunnel");

    private void SetStatus(string exePath, string status)
    {
        lock (_lock) _status[exePath] = status;
    }

    /// <summary>Meldung nur bei Zustandswechsel.</summary>
    private void Notice(RuleEntry rule, string state, Action? raise)
    {
        lock (_lock)
        {
            if (_lastNotice.TryGetValue(rule.ExePath, out var last) && last == state) return;
            _lastNotice[rule.ExePath] = state;
        }
        raise?.Invoke();
    }
}
