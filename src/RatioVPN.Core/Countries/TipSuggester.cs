using System.Collections.Concurrent;
using RatioVPN.Core.L10n;
using RatioVPN.Core.Routing;

namespace RatioVPN.Core.Countries;

/// <summary>Quelle für Namensanfragen von Programmen: (PID, Name). Unter Windows die DNS-Ereignisse (ETW).</summary>
public interface IDnsQuerySource
{
    /// <summary>Kann auf einem beliebigen Thread kommen.</summary>
    event Action<int, string>? Query;
}

/// <summary>Ein Vorschlag: dieses Programm ruft diese Seite auf, dieser Tipp passt. Country null = „ohne VPN“.</summary>
public sealed record Suggestion(
    string TipId, string Title, string ExePath, string ProgramName, string Domain, TipAction Action, string? Country, DateTime Time);

/// <summary>
/// Schlägt Länder-Tipps vor, wenn ein Programm eine passende Seite aufruft. Die Namen werden nur im Speicher mit den
/// Auslösern verglichen und danach verworfen; gemerkt werden nur Tipp-IDs (gemeldet, später, weggeklickt).
/// </summary>
public sealed class TipSuggester
{
    public const int MaxQueue = 512;
    public const int MaxCards = 3;
    private static readonly TimeSpan Repeat = TimeSpan.FromSeconds(5);

    private readonly VpnController _c;
    private readonly AutoPilot _ap;
    private readonly IProcessLookup _lookup;
    private readonly Func<DateTime> _clock;
    private readonly string _home;
    private readonly int _ownPid;
    private readonly ConcurrentQueue<(int Pid, string Name)> _queue = new();
    private readonly Dictionary<(int, string), DateTime> _recent = new();
    private readonly List<Suggestion> _cards = new();
    private readonly HashSet<string> _notified = new();
    private readonly HashSet<string> _later = new();
    private readonly HashSet<string> _applied = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();
    private DateOnly _day;

    public TipSuggester(VpnController c, AutoPilot ap, IProcessLookup lookup, IDnsQuerySource source, Func<DateTime> clock,
        string homeCountry, int ownPid)
    {
        _c = c;
        _ap = ap;
        _lookup = lookup;
        _clock = clock;
        _home = homeCountry.ToUpperInvariant();
        _ownPid = ownPid;
        _day = DateOnly.FromDateTime(clock());
        source.Query += OnQuery;
    }

    /// <summary>Geprüfte Anfragen seit Start (nach dem Überspringen von Wiederholungen).</summary>
    internal int Processed { get; private set; }

    /// <summary>Offene Vorschlagskarten, neueste zuerst.</summary>
    public IReadOnlyList<Suggestion> Cards { get { lock (_lock) return _cards.ToList(); } }

    public event Action? CardsChanged;

    private void OnQuery(int pid, string name)
    {
        // Nur Treffer einreihen: hält die Warteschlange frei und keine fremden Namen im Speicher.
        if (!_c.Settings.Suggestions.Enabled || _queue.Count >= MaxQueue || CountryTips.Match(name) == null) return;
        _queue.Enqueue((pid, name));
    }

    /// <summary>Warteschlange abarbeiten. Liefert die Vorschläge, die jetzt gemeldet werden sollen.</summary>
    public IReadOnlyList<Suggestion> Step()
    {
        var now = _clock();
        NewDay(now);
        foreach (var k in _recent.Where(kv => now - kv.Value >= Repeat).Select(kv => kv.Key).ToList()) _recent.Remove(k);

        var notify = new List<Suggestion>();
        bool changed = Recheck(now);
        int budget = MaxQueue;
        while (budget-- > 0 && _queue.TryDequeue(out var q))
        {
            var key = (q.Pid, q.Name.ToLowerInvariant());
            if (_recent.ContainsKey(key)) continue;
            _recent[key] = now;
            Processed++;
            var s = Decide(q.Pid, q.Name, now);
            if (s == null) continue;
            lock (_lock)
            {
                _cards.RemoveAll(x => x.TipId == s.TipId);
                _cards.Insert(0, s);
                if (_cards.Count > MaxCards) _cards.RemoveRange(MaxCards, _cards.Count - MaxCards);
            }
            changed = true;
            if (_notified.Add(s.TipId)) notify.Add(s);
        }
        if (changed) CardsChanged?.Invoke();
        return notify;
    }

    private void NewDay(DateTime now)
    {
        var today = DateOnly.FromDateTime(now);
        if (today == _day) return;
        _day = today;
        _notified.Clear();
        _later.Clear();
        _applied.Clear();
    }

    /// <summary>
    /// Offene Karten an die aktuelle Lage anpassen: Hauptschalter aus → alle weg; Karten, die nichts mehr ändern,
    /// verschwinden; ein geändertes Ziel (z. B. anderes Land) wird übernommen.
    /// </summary>
    private bool Recheck(DateTime now)
    {
        bool changed = false;
        lock (_lock)
        {
            for (int i = _cards.Count - 1; i >= 0; i--)
            {
                var card = _cards[i];
                var fresh = Current(card);
                if (fresh == card) continue;
                if (fresh == null) _cards.RemoveAt(i);
                else _cards[i] = fresh;
                changed = true;
            }
        }
        return changed;
    }

    /// <summary>Wie die Karte jetzt aussehen müsste (null = sie ändert nichts mehr oder ist nicht mehr erlaubt).</summary>
    private Suggestion? Current(Suggestion card)
    {
        var settings = _c.Settings.Suggestions;
        if (!settings.Enabled || settings.DismissedTips.Contains(card.TipId) || _later.Contains(card.TipId) || _applied.Contains(card.ExePath))
            return null;
        var tip = CountryTips.All.FirstOrDefault(t => t.Id == card.TipId);
        if (tip?.Trigger == null) return null;
        var fresh = Evaluate(tip, tip.Trigger, card.Domain, card.ExePath, card.Time);
        return fresh != null && fresh.Action == card.Action && fresh.Country == card.Country && fresh.ProgramName == card.ProgramName
            ? card : fresh;
    }

    private Suggestion? Decide(int pid, string name, DateTime now)
    {
        var settings = _c.Settings.Suggestions;
        if (!settings.Enabled) return null;
        if (CountryTips.Match(name) is not { } match || match.Tip.Trigger is not { } trigger) return null;
        var tip = match.Tip;
        if (settings.DismissedTips.Contains(tip.Id) || _later.Contains(tip.Id)) return null;

        if (pid <= 4 || pid == _ownPid) return null;
        var exe = _lookup.GetExePath(pid);
        if (string.IsNullOrEmpty(exe)) return null;
        if (string.Equals(FileName(exe), "svchost.exe", StringComparison.OrdinalIgnoreCase)) return null;
        if (_c.Settings.WindowRules.Any(r => r.Pid == pid)) return null;
        if (_applied.Contains(exe)) return null;
        return Evaluate(tip, trigger, match.Domain, exe, now);
    }

    /// <summary>Regel der Aktion für dieses Programm prüfen (Ausgangsland, Server im Land). null = ändert nichts.</summary>
    private Suggestion? Evaluate(CountryTip tip, TipTrigger trigger, string domain, string exe, DateTime now)
    {

        var rule = _c.Settings.Rules.FirstOrDefault(r => string.Equals(r.ExePath, exe, StringComparison.OrdinalIgnoreCase));
        string exit;
        bool viaTunnel;
        if (rule == null || (rule.Country.Length == 0 && rule.TunnelId.Length == 0)) { exit = _home; viaTunnel = false; }
        else if (rule.Country.Length > 0) { exit = rule.Country.ToUpperInvariant(); viaTunnel = true; }
        else if (rule.TunnelId == RoutingEngine.BlockRule || !_ap.Countries.IsConfirmed(rule.TunnelId)) return null;
        else { exit = _ap.Countries.EffectiveCountry(rule.TunnelId).ToUpperInvariant(); viaTunnel = true; }
        if (exit.Length == 0) return null;

        string? country = null;
        switch (trigger.Action)
        {
            case TipAction.Abroad:
            case TipAction.Country:
                if (trigger.Action == TipAction.Country && tip.Countries.Contains(exit, StringComparer.OrdinalIgnoreCase)) return null;
                // Nur eingeschaltete Server mit bestätigtem Land: sonst bliebe das Programm nach dem Klick blockiert.
                var have = _c.Tunnels.Where(t => _c.IsEnabled(t.Id) && _ap.Countries.IsConfirmed(t.Id))
                    .Select(t => _ap.Countries.EffectiveCountry(t.Id)).Where(x => x.Length > 0)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                country = tip.Countries.FirstOrDefault(x => have.Contains(x) && !string.Equals(x, exit, StringComparison.OrdinalIgnoreCase));
                if (country == null) return null;
                break;
            case TipAction.Home:
                if (!viaTunnel || exit == _home) return null;
                break;
            case TipAction.Direct:
                if (!viaTunnel) return null;
                break;
        }
        return new Suggestion(tip.Id, tip.LocalTitle, exe, ProgramName(exe, rule?.DisplayName), domain, trigger.Action,
            country?.ToUpperInvariant(), now);
    }

    private static string ProgramName(string exe, string? displayName)
    {
        if (!string.IsNullOrWhiteSpace(displayName)) return displayName;
        var n = Path.GetFileNameWithoutExtension(FileName(exe));
        return n.Length == 0 ? exe : char.ToUpperInvariant(n[0]) + n[1..];
    }

    /// <summary>Dateiname eines Windows-Pfads (auch unter Linux, wo \ kein Trenner ist).</summary>
    private static string FileName(string path) => path[(path.LastIndexOfAny(new[] { '\\', '/' }) + 1)..];

    /// <summary>Knopftext: „Chrome über 🇨🇴 Kolumbien“ bzw. „Chrome ohne VPN“.</summary>
    public static string ActionLabel(Suggestion s) =>
        s.Country != null ? L.T("suggest.via", s.ProgramName, CountryNames.Label(s.Country)) : L.T("suggest.direct", s.ProgramName);

    /// <summary>Titel der Meldung: „Tipp für lufthansa.com“.</summary>
    public static string NotifyTitle(Suggestion s) => L.T("suggest.notifyTitle", s.Domain);

    /// <summary>Text der Meldung: „{Tipp-Titel} – Chrome über 🇨🇴 Kolumbien?“.</summary>
    public static string NotifyText(Suggestion s) => L.T("suggest.notifyText", s.Title, ActionLabel(s));

    /// <summary>Vorschlag umsetzen: Länderwahl setzen bzw. ohne VPN.</summary>
    public void Apply(Suggestion s)
    {
        NewDay(_clock());
        var current = Current(s);
        if (current == null || current.Country != s.Country || current.Action != s.Action)
        {
            // Lage hat sich geändert (z. B. von Hand umgestellt): nichts überschreiben, Karte anpassen.
            RemoveCards(x => x.TipId == s.TipId);
            if (current != null) lock (_lock) _cards.Insert(0, current);
            if (current != null) CardsChanged?.Invoke();
            return;
        }
        if (s.Country != null) _c.AssignProgramCountry(s.ExePath, s.ProgramName, s.Country);
        else _c.AssignProgram(s.ExePath, s.ProgramName, null);
        NewDay(_clock());
        _applied.Add(s.ExePath);
        RemoveCards(x => x.TipId == s.TipId || string.Equals(x.ExePath, s.ExePath, StringComparison.OrdinalIgnoreCase));
        _ap.Raise(L.T("suggest.applied", ActionLabel(s)), false, AutoPilotEventKind.Info);
    }

    /// <summary>Karte für den Rest des Tages ausblenden.</summary>
    public void Later(string tipId)
    {
        NewDay(_clock());
        _later.Add(tipId);
        RemoveCards(x => x.TipId == tipId);
    }

    /// <summary>Tipp dauerhaft nicht mehr vorschlagen.</summary>
    public void Dismiss(string tipId)
    {
        _c.DismissTip(tipId);
        RemoveCards(x => x.TipId == tipId);
    }

    public void ResetDismissed() => _c.ResetDismissedTips();

    private void RemoveCards(Predicate<Suggestion> match)
    {
        int removed;
        lock (_lock) removed = _cards.RemoveAll(match);
        if (removed > 0) CardsChanged?.Invoke();
    }
}
