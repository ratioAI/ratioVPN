using System;
using System.Collections.Generic;
using System.ComponentModel;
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
    private static readonly TimeSpan StopPollInterval = TimeSpan.FromMilliseconds(200);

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
    private bool _isStopped;

    public BackgroundMode(Dispatcher dispatcher, Action<string> log)
    {
        _dispatcher = dispatcher;
        _log = log;
    }

    /// <summary>Oberfläche oder Installer verlangen das Ende; kommt im Takt-Thread.</summary>
    public event Action? StopRequested;

    /// <summary>Startet alles. false, wenn der Modus nicht laufen kann; der Grund steht im Protokoll, danach <see cref="Stop"/>.</summary>
    public bool Start(SettingsLocation location)
    {
        if (!location.IsMachine)
            return Fail($"nicht eingerichtet ({SettingsLocation.MarkerPath(SettingsLocation.MachineFolder)} fehlt oder der Ordner gehört nicht SYSTEM/Administratoren)");
        if (!AcquireInstance()) return Fail("eine andere Ratio-VPN-Instanz läuft und hat sich nicht beendet");
        var exeDir = AppContext.BaseDirectory;
        if (!File.Exists(Path.Combine(exeDir, "WinDivert.dll")) || !File.Exists(Path.Combine(exeDir, "WinDivert64.sys")))
            return Fail(L.T("app.divertMissing"));

        _controller = new VpnController(new SettingsStore(location.SettingsPath), new MachineDpapiProtector(), new WindowsProcessLookup(),
            new DivertService());
        try
        {
            foreach (var problem in _controller.Start()) _log("Hintergrund: " + problem);
        }
        catch (Exception ex) when (ex is Win32Exception or DllNotFoundException)
        {
            return Fail("Paketumleitung ließ sich nicht starten: " + ex.Message);
        }

        _discord = new DiscordNotifier(() => _controller.Settings.AutoPilot.DiscordWebhookUrl);
        _loop = new ControllerLoop(_controller, ScanProcesses, new WindowsDnsSystem(), checkPublicIps: true,
            new DispatcherSynchronizationContext(_dispatcher, DispatcherPriority.Background), _log);
        _loop.AutoPilot.EventRaised += OnAutoPilotEvent;
        _bridge = new ConsoleBridge(_controller, _loop, _log);
        _bridge.Start();
        _loop.Start();
        ListenForStop();
        _log($"Hintergrund gestartet: {_controller.Tunnels.Count} Verbindungen, Ratio Console {(_controller.Settings.ConsoleBridgeEnabled ? "erlaubt" : "nicht erlaubt")}");
        return true;
    }

    /// <summary>Alles schließen, Paketumleitung zuletzt. Im Takt-Thread aufrufen: dort gehört ihm die Instanz-Sperre.</summary>
    public void Stop()
    {
        if (_isStopped) return;
        _isStopped = true;
        _loop?.Dispose();
        _bridge?.Stop();
        try
        {
            _controller?.Dispose();
        }
        catch (Exception ex)
        {
            // Beim Beenden: festhalten und weitermachen, die Sperre muss trotzdem frei werden.
            _log("Hintergrund beenden: " + ex);
        }
        _discord?.Dispose();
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

    /// <summary>Wartet, bis der Hintergrund weg ist: sein Signal verschwindet mit dem Prozess.</summary>
    public static bool WaitUntilStopped(TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (EventWaitHandle.TryOpenExisting(StopEventName, out var stop))
        {
            stop.Dispose();
            if (DateTime.UtcNow >= until) return false;
            Thread.Sleep(StopPollInterval);
        }
        return true;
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
            _dispatcher.BeginInvoke(new Action(() => StopRequested?.Invoke()));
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
