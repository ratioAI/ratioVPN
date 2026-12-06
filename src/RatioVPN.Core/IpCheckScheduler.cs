using RatioVPN.Core.Countries;
using RatioVPN.Core.WireGuard;

namespace RatioVPN.Core;

/// <summary>
/// Prüft öffentliche IP und Land jeder Verbindung: automatisch einmal pro Sitzung nach dem Verbinden
/// (höchstens <c>maxParallel</c> gleichzeitig, Verbindungen für gewünschte Länder zuerst) und auf Knopfdruck alle.
/// Verbindungen ohne bekanntes Land, die nicht laufen, werden nacheinander kurz verbunden, geprüft und wieder
/// getrennt (schont das Verbindungslimit beim Anbieter). Ergebnisse gehen an die Automatik.
/// </summary>
public sealed class IpCheckScheduler
{
    private readonly VpnController _c;
    private readonly AutoPilot _ap;
    private readonly Func<string, CancellationToken, Task<PublicIpInfo>> _check;
    private readonly int _maxParallel;
    private readonly object _lock = new();
    private readonly HashSet<string> _checked = new();
    private readonly Dictionary<string, DateTime> _failedAt = new();
    private readonly HashSet<string> _running = new();
    private readonly Func<bool> _canCheck;

    /// <summary>Nach einer fehlgeschlagenen Prüfung frühestens so spät erneut automatisch versuchen.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(5);
    /// <summary>So lange darf eine Verbindung zur Erkennung ihres Landes brauchen, bis sie verbunden ist.</summary>
    public static readonly TimeSpan DetectTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Verbindung, die gerade nur zur Erkennung ihres Landes verbunden ist.</summary>
    private string? _detecting;
    private DateTime _detectStarted;

    /// <param name="canCheck">Nur prüfen, wenn true (z. B. Paketumleitung läuft) – sonst käme die echte IP heraus.</param>
    public IpCheckScheduler(VpnController c, AutoPilot ap, Func<string, CancellationToken, Task<PublicIpInfo>> check, int maxParallel = 2,
        Func<bool>? canCheck = null)
    {
        _canCheck = canCheck ?? (() => true);
        _c = c;
        _ap = ap;
        _check = check;
        _maxParallel = Math.Max(1, maxParallel);
    }

    public bool IsChecking(string tunnelId)
    {
        lock (_lock) return _running.Contains(tunnelId);
    }

    /// <summary>Startet fällige automatische Prüfungen (regelmäßig aus der Oberfläche aufrufen).</summary>
    public void Tick()
    {
        if (!_canCheck()) return;
        var wanted = WantedCountries();
        var ordered = _c.Tunnels
            .OrderBy(t => wanted.Contains(_ap.Countries.EffectiveCountry(t.Id)) ? 0 : 1)
            .ToList();
        foreach (var t in ordered)
        {
            if (!_c.IsEnabled(t.Id) || t.State != TunnelState.Connected) continue;
            lock (_lock)
            {
                if (_running.Count >= _maxParallel) return;
                if (_checked.Contains(t.Id) || _running.Contains(t.Id)) continue;
                if (_failedAt.TryGetValue(t.Id, out var failed) && DateTime.UtcNow - failed < RetryAfter) continue;
                _running.Add(t.Id);
            }
            _ = RunAsync(t.Id);
        }
        Detect();
    }

    /// <summary>Länder, die Programm- oder Automatik-Regeln gerade wollen.</summary>
    private HashSet<string> WantedCountries()
    {
        var s = _c.Settings;
        return s.Rules.Select(r => r.Country)
            .Concat((s.AutoRules ?? new()).Where(r => r.Enabled).Select(r => r.Country))
            .Where(x => x.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Einmalige Erkennung: immer nur eine Verbindung ohne bekanntes Land kurz verbinden.</summary>
    private void Detect()
    {
        if (_detecting != null)
        {
            var t = _c.GetTunnel(_detecting);
            bool done, failed;
            lock (_lock)
            {
                done = _checked.Contains(_detecting);
                failed = _failedAt.ContainsKey(_detecting) && !_running.Contains(_detecting);
                if (_running.Contains(_detecting)) return; // Prüfung läuft noch
            }
            bool timedOut = !done && !failed && DateTime.UtcNow - _detectStarted > DetectTimeout;
            if (t == null || done || failed || timedOut)
            {
                if (timedOut) lock (_lock) _failedAt[_detecting] = DateTime.UtcNow;
                if (t != null && !Needed(t.Id)) t.Stop();
                _detecting = null;
            }
            else return; // wartet auf die Verbindung
        }

        foreach (var t in _c.Tunnels)
        {
            if (!_c.IsEnabled(t.Id) || t.IsRunning || _ap.Countries.EffectiveCountry(t.Id).Length > 0) continue;
            lock (_lock)
            {
                if (_checked.Contains(t.Id) || _running.Contains(t.Id)) continue;
                if (_failedAt.TryGetValue(t.Id, out var failedAt) && DateTime.UtcNow - failedAt < RetryAfter) continue;
            }
            _detecting = t.Id;
            _detectStarted = DateTime.UtcNow;
            // Nicht im Takt der Oberfläche: Start löst den Servernamen per DNS auf und kann dauern.
            ThreadPool.QueueUserWorkItem(static t => { try { t.Start(); } catch { } }, t, preferLocal: false);
            return;
        }
    }

    /// <summary>Verbindung wird gebraucht (Regel zeigt darauf, oder die Automatik hält alle Verbindungen bereit).</summary>
    private bool Needed(string id) => _c.IsTunnelInUse(id) || _c.Settings.AutoPilot.Enabled;

    /// <summary>Eine Verbindung jetzt prüfen (Knopf). null = Erfolg, sonst Fehlertext. Läuft schon eine Prüfung, keine zweite.</summary>
    public async Task<string?> CheckOneAsync(string id)
    {
        if (!_canCheck()) return "Paketumleitung läuft nicht – die Prüfung würde deine echte IP zeigen.";
        lock (_lock)
        {
            if (_running.Contains(id)) return "Prüfung läuft bereits …";
            _running.Add(id);
        }
        return await RunAsync(id);
    }

    /// <summary>Prüft alle aktivierten, verbundenen Verbindungen (unabhängig davon, ob schon geprüft).</summary>
    public async Task CheckAllAsync()
    {
        if (!_canCheck()) return;
        var ids = _c.Tunnels.Where(t => _c.IsEnabled(t.Id) && t.State == TunnelState.Connected).Select(t => t.Id).ToList();
        using var gate = new SemaphoreSlim(_maxParallel);
        var tasks = ids.Select(async id =>
        {
            await gate.WaitAsync();
            try
            {
                lock (_lock)
                {
                    if (_running.Contains(id)) return; // läuft schon automatisch
                    _running.Add(id);
                }
                await RunAsync(id);
            }
            finally { gate.Release(); }
        }).ToList();
        await Task.WhenAll(tasks);
    }

    private async Task<string?> RunAsync(string id)
    {
        try
        {
            var info = await _check(id, CancellationToken.None);
            var ip = info.Ip.Trim();
            if (ip.Length == 0) throw new InvalidOperationException("leere Antwort");
            lock (_lock)
            {
                _checked.Add(id);
                _failedAt.Remove(id);
            }
            _ap.ReportPublicIp(id, ip, info.Country);
            return null;
        }
        catch (Exception ex)
        {
            lock (_lock) _failedAt[id] = DateTime.UtcNow;
            return ex.Message;
        }
        finally
        {
            lock (_lock) _running.Remove(id);
        }
    }
}
