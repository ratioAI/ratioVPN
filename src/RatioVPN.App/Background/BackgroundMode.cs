using System;
using System.Collections.Generic;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Windows.Threading;
using RatioVPN.App.Bridge;
using RatioVPN.Core;
using RatioVPN.Core.L10n;
using RatioVPN.Core.Settings;
using RatioVPN.Core.Windows;

namespace RatioVPN.App.Background;

/// <summary>
/// „--hintergrund“: Ratio VPN ohne Fenster und Infobereich, gestartet von der Aufgabe „Ratio VPN Hintergrund“ als SYSTEM.
/// Verbindungen, Automatik, Länderwahl, DNS, IP-Prüfung und die Pipe laufen. Fenster der angemeldeten Benutzer sieht SYSTEM
/// nicht, deshalb greifen hier Fenster-Regeln und Automatik-Regeln mit Fenstertitel nicht.
/// </summary>
internal sealed class BackgroundMode
{
    /// <summary>Signal der Oberfläche oder der Einrichtung: Hintergrund beenden, damit sie übernehmen kann.</summary>
    public const string StopEventName = @"Global\RatioVPN_Background";

    /// <summary>So lange wartet der Hintergrund auf eine Oberfläche, die sich gerade beendet.</summary>
    private static readonly TimeSpan InstanceTimeout = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Beim Systemstart ist die Paketumleitung manchmal noch nicht bereit. Die Aufgabenplanung startet einen Prozess, der nach
    /// dem Start mit Fehler endet, nicht neu: deshalb selbst so oft in diesem Abstand neu versuchen.
    /// </summary>
    private const int StartAttempts = 10;
    private static readonly TimeSpan StartRetryDelay = TimeSpan.FromMinutes(1);

    /// <summary>
    /// SYSTEM und Administratoren voll: Objekte, die SYSTEM anlegt, dürfte die Oberfläche (Administrator) sonst nur sehen,
    /// aber weder setzen noch übernehmen.
    /// </summary>
    private static readonly SecurityIdentifier[] FullAccessSids =
    {
        new(WellKnownSidType.LocalSystemSid, null),
        new(WellKnownSidType.BuiltinAdministratorsSid, null),
    };

    private readonly Dispatcher _dispatcher;
    private readonly Action<string> _log;
    private Mutex? _mutex;
    private EventWaitHandle? _stopEvent;
    private EventWaitHandle? _exitEvent;
    private VpnController? _controller;
    private ControllerLoop? _loop;
    private ConsoleBridge? _bridge;
    private DiscordNotifier? _discord;
    private DispatcherTimer? _retryTimer;
    private bool _isStopped;

    public BackgroundMode(Dispatcher dispatcher, Action<string> log)
    {
        _dispatcher = dispatcher;
        _log = log;
    }

    /// <summary>Ende verlangt, mit Exit-Code: 0 von Oberfläche, Einrichtung oder Installer, 1 nach dem letzten Startversuch. Kommt im Takt-Thread.</summary>
    public event Action<int>? ExitRequested;

    /// <summary>
    /// Startet alles; scheitert die Paketumleitung, folgen weitere Versuche. false, wenn der Modus gar nicht laufen kann; der
    /// Grund steht im Protokoll, danach <see cref="Stop"/>.
    /// </summary>
    public bool Start(SettingsLocation location)
    {
        if (location.MachineFolderUntrusted)
            return Fail($"{SettingsLocation.MachineFolder} ist nicht mehr nur für SYSTEM und Administratoren zugänglich; --hintergrund-einrichten erneut ausführen");
        if (!location.IsMachine) return Fail($"nicht eingerichtet ({SettingsLocation.MarkerPath(SettingsLocation.MachineFolder)} fehlt)");
        if (!AcquireInstance()) return Fail("eine andere Ratio-VPN-Instanz läuft und hat sich nicht beendet");
        var exeDir = AppContext.BaseDirectory;
        if (!File.Exists(Path.Combine(exeDir, "WinDivert.dll")) || !File.Exists(Path.Combine(exeDir, "WinDivert64.sys")))
            return Fail(L.T("app.divertMissing"));
        ListenForStop();
        StartServices(location, attempt: 1);
        return true;
    }

    /// <summary>Alles schließen, Paketumleitung zuletzt. Im Takt-Thread aufrufen: dort gehört ihm die Instanz-Sperre.</summary>
    public void Stop()
    {
        if (_isStopped) return;
        _isStopped = true;
        _retryTimer?.Stop();
        StopServices();
        _stopEvent?.Dispose();
        _exitEvent?.Dispose();
        _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        _log("Hintergrund beendet");
    }

    /// <summary>Bittet einen laufenden Hintergrund, sich zu beenden. false, wenn keiner läuft.</summary>
    public static bool RequestStop()
    {
        if (!EventWaitHandle.TryOpenExisting(StopEventName, out var stop)) return false;
        using (stop) stop.Set();
        return true;
    }

    /// <summary>Instanz-Sperre und Signale bleiben über alle Versuche: Oberfläche und Einrichtung können den Hintergrund jederzeit beenden.</summary>
    private void StartServices(SettingsLocation location, int attempt)
    {
        try
        {
            StartController(location);
        }
        catch (Exception ex)
        {
            // Jeder Startfehler kann vorübergehend sein: Treiber, Filterdienst, die Pipe einer Oberfläche, die gerade endet.
            _log($"Hintergrund startet nicht (Versuch {attempt} von {StartAttempts}): {ex}");
            StopServices();
            if (attempt < StartAttempts) RetryLater(location, attempt + 1);
            else ExitRequested?.Invoke(1);
        }
    }

    private void RetryLater(SettingsLocation location, int attempt)
    {
        _retryTimer = new DispatcherTimer(StartRetryDelay, DispatcherPriority.Background, (_, _) =>
        {
            _retryTimer?.Stop();
            if (!_isStopped) StartServices(location, attempt);
        }, _dispatcher);
    }

    private void StartController(SettingsLocation location)
    {
        var controller = new VpnController(new SettingsStore(location.SettingsPath), new MachineDpapiProtector(), new WindowsProcessLookup(),
            new DivertService());
        _controller = controller;
        foreach (var problem in controller.Start()) _log("Hintergrund: " + problem);

        _discord = new DiscordNotifier(() => controller.Settings.AutoPilot.DiscordWebhookUrl);
        _loop = new ControllerLoop(controller, ScanProcesses, new WindowsDnsSystem(), checkPublicIps: true,
            new DispatcherSynchronizationContext(_dispatcher, DispatcherPriority.Background), _log);
        _loop.AutoPilot.SeesWindows = false;
        _loop.AutoPilot.EventRaised += OnAutoPilotEvent;
        _bridge = new ConsoleBridge(controller, _loop, _log);
        _bridge.Start();
        _loop.Start();
        _log($"Hintergrund gestartet: {controller.Tunnels.Count} Verbindungen, Ratio Console {(controller.Settings.ConsoleBridgeEnabled ? "erlaubt" : "nicht erlaubt")}");
    }

    /// <summary>Takt, Pipe und Paketumleitung schließen, Paketumleitung zuletzt.</summary>
    private void StopServices()
    {
        _loop?.Dispose();
        _loop = null;
        _bridge?.Stop();
        _bridge = null;
        try
        {
            _controller?.Dispose();
        }
        catch (Exception ex)
        {
            // Beim Beenden: festhalten und weitermachen, die Sperre muss trotzdem frei werden.
            _log("Hintergrund beenden: " + ex);
        }
        _controller = null;
        _discord?.Dispose();
        _discord = null;
    }

    private bool Fail(string reason)
    {
        _log("Hintergrund startet nicht: " + reason);
        return false;
    }

    /// <summary>Instanz-Sperre wie die Oberfläche; eine Oberfläche, die gerade die Aufgabe gestartet hat, bekommt Zeit zum Beenden.</summary>
    private bool AcquireInstance()
    {
        var mutex = MutexAcl.Create(initiallyOwned: true, App.MutexName, out bool createdNew, CreateMutexSecurity());
        if (!createdNew && !App.WaitForMutex(mutex, InstanceTimeout))
        {
            mutex.Dispose();
            return false;
        }
        _mutex = mutex;
        _stopEvent = EventWaitHandleAcl.Create(false, EventResetMode.AutoReset, StopEventName, out _, CreateEventSecurity());
        _exitEvent = EventWaitHandleAcl.Create(false, EventResetMode.AutoReset, App.ExitEventName, out _, CreateEventSecurity());
        return true;
    }

    private void ListenForStop()
    {
        var signals = new WaitHandle[] { _stopEvent!, _exitEvent! };
        new Thread(() =>
        {
            int signal = WaitHandle.WaitAny(signals);
            _log(signal == 0 ? "Hintergrund: Oberfläche übernimmt" : "Hintergrund: Beenden angefordert");
            _dispatcher.BeginInvoke(new Action(() => ExitRequested?.Invoke(0)));
        }) { IsBackground = true, Name = "Hintergrund-Signal" }.Start();
    }

    /// <summary>Nur Prozesse: Fenster der Benutzersitzungen sind für SYSTEM nicht sichtbar.</summary>
    private static SystemSnapshot ScanProcesses(IReadOnlyCollection<string> exeNames) =>
        new(Array.Empty<WindowInfo>(), ProcessEnumerator.Find(exeNames));

    private void OnAutoPilotEvent(AutoPilotEvent e)
    {
        _log("Automatik: " + e.Message);
        if (e.Important) _discord?.Post(e.Message);
    }

    private static MutexSecurity CreateMutexSecurity()
    {
        var security = new MutexSecurity();
        foreach (var sid in FullAccessSids) security.AddAccessRule(new MutexAccessRule(sid, MutexRights.FullControl, AccessControlType.Allow));
        return security;
    }

    private static EventWaitHandleSecurity CreateEventSecurity()
    {
        var security = new EventWaitHandleSecurity();
        foreach (var sid in FullAccessSids)
            security.AddAccessRule(new EventWaitHandleAccessRule(sid, EventWaitHandleRights.FullControl, AccessControlType.Allow));
        return security;
    }
}
