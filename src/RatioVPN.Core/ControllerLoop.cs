using RatioVPN.Core.Countries;
using RatioVPN.Core.Dns;

namespace RatioVPN.Core;

/// <summary>Der Thread, in dem Einstellungen und Regeln geändert werden, und sein Takt.</summary>
public interface IControllerLoop
{
    /// <summary>Führt die Aktion im Takt-Thread aus und liefert ihr Ergebnis (oder ihren Fehler).</summary>
    Task<T> InvokeAsync<T>(Func<T> action);

    /// <summary>Hängt die Aktion an den Takt-Thread an, ohne zu warten.</summary>
    void Post(Action action);

    /// <summary>Nach jedem Durchlauf, im Takt-Thread.</summary>
    event Action? Stepped;
}

/// <summary>
/// Der Takt von Ratio VPN ohne Fenster: alle zwei Sekunden Fensterregeln aufräumen, Paketumleitung erneut versuchen,
/// Programme suchen, Länderwahl, Automatik, DNS-Wahl und IP-Prüfung. Oberfläche und Hintergrundmodus nutzen dieselbe
/// Schleife; mit Synchronisationskontext läuft alles dort (in der Oberfläche im UI-Thread, wie bisher).
/// </summary>
public sealed class ControllerLoop : IControllerLoop, IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    private readonly VpnController _controller;
    private readonly Func<IReadOnlyCollection<string>, SystemSnapshot> _scan;
    private readonly SynchronizationContext? _context;
    private readonly Action<string>? _log;
    private readonly Timer _timer;
    private readonly object _timerLock = new();
    /// <summary>Ohne Kontext: hält Durchläufe und Aufträge von außen auseinander.</summary>
    private readonly object _runLock = new();
    private volatile bool _disposed;

    /// <param name="scan">Sucht Fenster und die genannten Programmdateien.</param>
    /// <param name="checkPublicIps">Öffentliche IPs prüfen (aus in der Vorschau).</param>
    /// <param name="context">Wo Durchläufe und Aufträge laufen; null = Thread-Pool, nacheinander.</param>
    public ControllerLoop(VpnController controller, Func<IReadOnlyCollection<string>, SystemSnapshot> scan, IDnsSystem dnsSystem,
        bool checkPublicIps, SynchronizationContext? context, Action<string>? log)
    {
        _controller = controller;
        _scan = scan;
        _context = context;
        _log = log;
        AutoPilot = new AutoPilot(controller);
        Countries = new CountryAssigner(controller, AutoPilot);
        Dns = new DnsRoute(controller, AutoPilot, dnsSystem);
        IpChecks = checkPublicIps
            ? new IpCheckScheduler(controller, AutoPilot, (id, ct) => controller.CheckPublicIpAsync(id, ct),
                canCheck: () => controller.CanCheckPublicIp)
            : null;
        _timer = new Timer(_ => OnTimer());
    }

    public AutoPilot AutoPilot { get; }

    /// <summary>Löst die Länderwahl der Programme in konkrete Server auf.</summary>
    public CountryAssigner Countries { get; }

    /// <summary>Wählt den Tunnel für die Namensauflösung von Windows.</summary>
    public DnsRoute Dns { get; }

    /// <summary>Prüft öffentliche IPs (null, wenn ausgeschaltet).</summary>
    public IpCheckScheduler? IpChecks { get; }

    /// <summary>Letzter gelungener Scan.</summary>
    public SystemSnapshot? LastSnapshot { get; private set; }

    public event Action? Stepped;

    public void Start() => Arm();

    /// <summary>Ein Durchlauf; nur im Takt-Thread aufrufen.</summary>
    public void Step()
    {
        try
        {
            _controller.PruneWindowRules();
            _controller.RetryCapture();
            LastSnapshot = _scan(AutoPilot.ProcessExeNames);
            Countries.Step(); // Länderwahl der Programme zuerst – die Automatik weicht deren Servern aus
            AutoPilot.Step(LastSnapshot);
            Dns.Step();
            IpChecks?.Tick();
        }
        catch (Exception ex)
        {
            _log?.Invoke("Automatik: " + ex);
        }
        Stepped?.Invoke();
    }

    public Task<T> InvokeAsync<T>(Func<T> action)
    {
        if (_disposed) return Task.FromException<T>(new ObjectDisposedException(nameof(ControllerLoop)));
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() =>
        {
            try
            {
                done.SetResult(action());
            }
            catch (Exception ex)
            {
                // Der Fehler gehört dem Aufrufer, der auf die Aufgabe wartet.
                done.SetException(ex);
            }
        });
        return done.Task;
    }

    public void Post(Action action)
    {
        if (_context != null) _context.Post(_ => action(), null);
        else ThreadPool.QueueUserWorkItem(_ => { lock (_runLock) action(); });
    }

    public void Dispose()
    {
        lock (_timerLock)
        {
            if (_disposed) return;
            _disposed = true;
            _timer.Dispose();
        }
    }

    /// <summary>Erst nach dem Durchlauf neu stellen (wie der Zeitgeber der Oberfläche bisher): Durchläufe stauen sich nie.</summary>
    private void Arm()
    {
        lock (_timerLock)
        {
            if (!_disposed) _timer.Change(Interval, Timeout.InfiniteTimeSpan);
        }
    }

    private void OnTimer()
    {
        if (_context != null) _context.Post(_ => RunTimedStep(), null);
        else
        {
            lock (_runLock) RunTimedStep();
        }
    }

    private void RunTimedStep()
    {
        if (_disposed) return;
        try
        {
            Step();
        }
        finally
        {
            Arm();
        }
    }
}
