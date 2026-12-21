using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using RatioVPN.App.Background;
using RatioVPN.App.Bridge;
using RatioVPN.Core;
using RatioVPN.Core.Diagnostics;
using RatioVPN.Core.Settings;
using RatioVPN.Core.Windows;
using RatioVPN.Core.L10n;

namespace RatioVPN.App;

public partial class App : Application
{
    internal const string MutexName = "Global\\RatioVPN_SingleInstance";
    private const string ShowEventName = "Global\\RatioVPN_Show";
    internal const string ExitEventName = "Global\\RatioVPN_Exit";
    private const string LogFileName = "fehler.log";
    /// <summary>So lange wartet eine neue Instanz, bis eine laufende alte Version sich beendet hat.</summary>
    private static readonly TimeSpan TakeOverTimeout = TimeSpan.FromSeconds(15);
    /// <summary>So lange wartet die Oberfläche auf den Hintergrund, der das Signal zum Beenden schon angenommen hat.</summary>
    private static readonly TimeSpan BackgroundStopTimeout = TimeSpan.FromMinutes(1);
    private EventWaitHandle? _exitEvent;

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private VpnController? _controller;
    private TrayIcon? _tray;
    private RatioVPN.Core.Windows.DnsQueryWatcher? _dnsWatcher;
    private MainWindow? _window;
    private bool _exiting;
    private bool _systemShuttingDown;
    private RatioVPN.Core.Update.HttpUpdateTransport? _updateHttp;
    private ConsoleBridge? _bridge;
    private BackgroundMode? _background;

    /// <summary>Protokoll im Benutzerprofil; im Hintergrundmodus im Maschinenordner.</summary>
    public static string LogPath { get; private set; } = Path.Combine(SettingsLocation.UserFolder, LogFileName);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;
        AppDomain.CurrentDomain.UnhandledException += OnCrash;
        // Klicks im Infobereich-Menü laufen über WinForms; ohne diese Zeile zeigt WinForms bei einem Fehler sein eigenes Dialogfenster.
        System.Windows.Forms.Application.ThreadException += (_, args) => ReportUiError(args.Exception);
        if (RunBackgroundSetup(e.Args)) return;

        var settings = FindSettings();
        // Sprache vor dem ersten Text festlegen: Einstellung, sonst Windows-Sprache
        string? languageSetting = null;
        try { languageSetting = new SettingsStore(settings.SettingsPath).Load().Ui.Language; } catch { }
        L.Language = L.Pick(languageSetting, System.Globalization.CultureInfo.CurrentUICulture.Name);

        // Vom Installer aufgerufen: nur den Autostart setzen oder entfernen, dann beenden (keine zweite Instanz)
        var autostartArg = e.Args.FirstOrDefault(a => a.StartsWith("--autostart=", StringComparison.OrdinalIgnoreCase));
        if (autostartArg != null)
        {
            bool on = autostartArg.EndsWith("=on", StringComparison.OrdinalIgnoreCase);
            Environment.ExitCode = AutostartTask.Set(on) ? 0 : 1;
            Shutdown();
            return;
        }

        if (e.Args.Contains(BackgroundTaskXml.Argument, StringComparer.OrdinalIgnoreCase))
        {
            RunInBackground(settings);
            return;
        }

        // Nur eine Instanz: eine zweite holt das bestehende Fenster nach vorn.
        _mutex = new Mutex(true, MutexName, out bool first);
        if (!first && BackgroundMode.RequestStop())
        {
            if (!TakeOverFromBackground(_mutex)) return;
        }
        else if (!first)
        {
            if (!OtherInstanceIsOlderBuild())
            {
                try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch { }
                Shutdown();
                return;
            }
            // Eine andere (ältere) Version läuft noch, z. B. im Infobereich: beenden und übernehmen.
            try { EventWaitHandle.OpenExisting(ExitEventName).Set(); } catch { }
            if (!WaitForMutex(_mutex, TakeOverTimeout))
            {
                MessageBox.Show(L.T("app.oldRunning"),
                    "Ratio VPN", MessageBoxButton.OK, MessageBoxImage.Warning);
                Shutdown();
                return;
            }
        }
        _exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);
        new Thread(() =>
        {
            if (_exitEvent.WaitOne() && !_exiting) Dispatcher.Invoke(() => Quit(restartBackground: false));
        }) { IsBackground = true }.Start();
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        new Thread(() =>
        {
            while (_showEvent.WaitOne())
            {
                if (_exiting) break;
                Dispatcher.BeginInvoke(new Action(ShowWindow));
            }
        }) { IsBackground = true }.Start();

        string? banner = null;
        var exeDir = AppContext.BaseDirectory;
        if (!File.Exists(Path.Combine(exeDir, "WinDivert.dll")) || !File.Exists(Path.Combine(exeDir, "WinDivert64.sys")))
        {
            banner = L.T("app.divertMissing");
        }

        var capture = banner == null ? new DivertService() : null;
        ISecretProtector protector = settings.IsMachine ? new MachineDpapiProtector() : new DpapiProtector();
        _controller = new VpnController(new SettingsStore(settings.SettingsPath), protector, new WindowsProcessLookup(), capture);
        try
        {
            var problems = _controller.Start();
            if (problems.Count > 0) banner = string.Join("\n", problems);
        }
        catch (Win32Exception ex)
        {
            banner = L.T("controller.captureFailed", ex.Message);
            Log(ex.ToString());
        }
        catch (DllNotFoundException ex)
        {
            banner = L.T("app.divertLoad");
            Log(ex.ToString());
        }
        var untrusted = UntrustedMachineFolderNotice(settings);
        if (untrusted != null) banner = banner == null ? untrusted : untrusted + "\n" + banner;

        // Nach dem Umstieg auf eine neue Version: Autostart auf diese exe umstellen (im Hintergrund, blockiert den Start nicht).
        var self = Environment.ProcessPath;
        if (self != null)
            ThreadPool.QueueUserWorkItem(_ =>
            {
                if (AutostartTask.IsEnabled() && AutostartTask.EnsurePointsTo(self)) Log("Autostart zeigt jetzt auf " + self);
            });

        // Statistik: beim ersten Start von 2.0 einmalig rückwirkend aus fehler.log füllen
        var statsPath = Path.Combine(Path.GetDirectoryName(LogPath)!, "statistik.jsonl");
        bool firstStats = !File.Exists(statsPath);
        var stats = new RatioVPN.Core.Stats.StatsStore(statsPath);
        if (firstStats)
        {
            try { Log($"Statistik: {RatioVPN.Core.Stats.LogBackfill.Import(LogPath, stats)} Ereignisse aus dem Protokoll übernommen"); }
            catch (Exception ex) { Log("Statistik-Rückblick: " + ex.Message); }
        }

        _updateHttp = new RatioVPN.Core.Update.HttpUpdateTransport(MainViewModel.AppVersion);
        var updates = new RatioVPN.Core.Update.UpdateService(_updateHttp, RatioVPN.Core.Update.SemVer.Of(typeof(App).Assembly));
        _dnsWatcher = new RatioVPN.Core.Windows.DnsQueryWatcher();
        var vm = new MainViewModel(_controller, ShellOptions.Default with { Stats = stats, Updates = updates, DnsQueries = _dnsWatcher })
            { StartupBanner = banner ?? "" };
        _dnsWatcher.Stopped += reason =>
        {
            Log("Tipp-Vorschläge aus: DNS-Ereignisse beendet (" + reason + ")");
            Dispatcher.BeginInvoke(new Action(() => vm.SuggestionsUnavailable = L.T("settings.suggestUnavailable", reason)));
        };
        var watchError = _dnsWatcher.Start();
        if (watchError != null)
        {
            Log("Tipp-Vorschläge aus: DNS-Ereignisse nicht lesbar (" + watchError + ")");
            vm.SuggestionsUnavailable = L.T("settings.suggestUnavailable", watchError);
        }

        // Zuverlässigkeit der letzten 24 h übernehmen (Statistik kennt Namen, die Automatik IDs)
        var idByName = _controller.Tunnels.GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);
        vm.AutoPilot.SeedFailures(stats.RecentFailures(TimeSpan.FromHours(24))
            .Where(f => idByName.ContainsKey(f.TunnelName))
            .Select(f => (idByName[f.TunnelName], f.Time)));
        _bridge = new ConsoleBridge(_controller, vm.Loop, Log);
        _bridge.Start();
        _window = new MainWindow(vm);
        _window.Closing += (_, args) =>
        {
            if (_exiting) return;
            if (_controller.Settings.MinimizeToTray)
            {
                args.Cancel = true;
                _window.Hide();
                _tray?.ShowHintOnce();
            }
            else
            {
                args.Cancel = true;
                ExitApp();
            }
        };

        _tray = new TrayIcon(ShowWindow, ExitApp, () => vm.AutoPilotEnabled, v => vm.AutoPilotEnabled = v);
        vm.TrayStatusChanged += (status, tip) => _tray?.SetStatus(status, tip);
        vm.NotifyRequested += (title, text) => { if (_window?.IsVisible != true) _tray?.Notify(title, text); };
        vm.SuggestionNotify += (title, text) =>
        {
            if (_window?.IsActive == true) return;
            _tray?.Notify(title, text, () => { ShowWindow(); vm.CurrentPage = Page.Cockpit; });
        };
        vm.UpdateOfferChanged += version =>
        {
            _tray?.SetUpdate(version.Length == 0 ? null : L.T("tray.update", version), () => { ShowWindow(); vm.CurrentPage = Page.Settings; });
            if (version.Length > 0 && _window?.IsVisible != true) _tray?.Notify(L.T("tray.update", version), L.T("tray.updateText", version));
        };
        vm.InstallerReady += (path, sha256) =>
        {
            try
            {
                // Bis zum Start offen halten: so kann niemand die geprüfte Datei noch austauschen.
                using var locked = RatioVPN.Core.Update.UpdateService.OpenVerified(path, sha256);
                if (locked == null)
                {
                    Log("Installer starten: Datei wurde nach der Prüfung verändert oder fehlt.");
                    MessageBox.Show(L.T("update.rejected", L.T("update.reasonHash")), "Ratio VPN", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
            }
            catch (Exception ex)
            {
                Log("Installer starten: " + ex);
                MessageBox.Show(L.T("update.startFailed", ex.Message), "Ratio VPN", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            // Den Hintergrund startet der Installer nach dem Austausch der Dateien selbst, auch wenn er abgebrochen wird.
            Quit(restartBackground: false);
        };
        vm.RefreshFast();

        bool minimized = e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase)) || _controller.Settings.StartMinimized;
        if (!minimized || banner != null) _window.Show();
    }

    /// <summary>Einrichtung des Hintergrundmodus (Setup-Skript der Konsole): erledigen und beenden, keine zweite Instanz.</summary>
    private bool RunBackgroundSetup(string[] args)
    {
        if (args.Contains(BackgroundSetup.InstallArgument, StringComparer.OrdinalIgnoreCase)) ExitWith(BackgroundSetup.Install());
        else if (args.Contains(BackgroundSetup.RemoveArgument, StringComparer.OrdinalIgnoreCase)) ExitWith(BackgroundSetup.Remove());
        else return false;
        return true;
    }

    /// <summary>
    /// Der Hintergrund (Jarvis) beendet sich, die Oberfläche übernimmt samt Pipe. Er hat das Signal schon angenommen und
    /// startet nicht von selbst neu: Gibt die Oberfläche zu früh auf, liefe danach keiner von beiden.
    /// </summary>
    private bool TakeOverFromBackground(Mutex mutex)
    {
        if (WaitForMutex(mutex, BackgroundStopTimeout)) return true;
        Log($"Hintergrund hat sich nach {BackgroundStopTimeout.TotalSeconds:0} s nicht beendet");
        MessageBox.Show(L.T("app.backgroundRunning"), "Ratio VPN", MessageBoxButton.OK, MessageBoxImage.Warning);
        Shutdown();
        return false;
    }

    /// <summary>Läuft gerade eine andere RatioVPN.exe (anderer Pfad oder anderer Build)?</summary>
    private static bool OtherInstanceIsOlderBuild()
    {
        try
        {
            var me = System.Diagnostics.Process.GetCurrentProcess();
            var myPath = Environment.ProcessPath ?? "";
            var myStamp = File.GetLastWriteTimeUtc(myPath);
            foreach (var p in System.Diagnostics.Process.GetProcessesByName(me.ProcessName))
            {
                if (p.Id == me.Id) continue;
                var path = WindowEnumerator.ExePath(p.Id);
                if (path == null) continue;
                if (!string.Equals(path, myPath, StringComparison.OrdinalIgnoreCase)) return true;
                if (File.GetLastWriteTimeUtc(path) != myStamp) return true;
                // Gleiche Datei – aber wurde sie nach dem Start der alten Instanz neu gebaut?
                try { if (p.StartTime.ToUniversalTime() < myStamp) return true; } catch { }
            }
        }
        catch { }
        return false;
    }

    private void ShowWindow()
    {
        if (_window == null) return;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
        _window.Topmost = true;
        _window.Topmost = false;
    }

    /// <summary>Beenden durch den Nutzer: ist der Hintergrundmodus eingerichtet, übernimmt er danach wieder.</summary>
    public void ExitApp() => Quit(restartBackground: true);

    private void Quit(bool restartBackground)
    {
        if (_exiting) return;
        _exiting = true;
        try { _window?.ViewModel.Stop(); } catch { }
        _bridge?.Stop();
        try { _controller?.Dispose(); } catch (Exception ex) { Log(ex.ToString()); }
        _dnsWatcher?.Dispose();
        _tray?.Dispose();
        _updateHttp?.Dispose();
        _showEvent?.Set();
        _window?.Close();
        try { _mutex?.ReleaseMutex(); } catch { }
        if (restartBackground && FindSettings().IsMachine) StartBackgroundTask();
        Shutdown();
    }

    /// <summary>Nach dem Freigeben der Instanz-Sperre, sonst wartet der Hintergrund erst auf sie.</summary>
    private static void StartBackgroundTask()
    {
        var started = BackgroundTask.Start();
        if (!started.Ok) Log("Hintergrund starten: " + started.Output);
    }

    /// <summary>Sonst arbeitet die Oberfläche still mit dem alten Stand im Benutzerprofil, und niemand erfährt, warum der Hintergrund fehlt.</summary>
    private static string? UntrustedMachineFolderNotice(SettingsLocation settings)
    {
        if (!settings.MachineFolderUntrusted) return null;
        Log($"Maschinen-Einstellungen nicht genutzt: {SettingsLocation.MachineFolder} ist nicht mehr nur für SYSTEM und Administratoren zugänglich");
        return L.T("app.machineUntrusted", SettingsLocation.MachineFolder);
    }

    /// <summary>Maschinen-Einstellungen, solange der Hintergrundmodus eingerichtet ist, sonst die des Benutzers.</summary>
    private static SettingsLocation FindSettings() =>
        SettingsLocation.Select(SettingsLocation.UserFolder, SettingsLocation.MachineFolder, MachineFolder.IsTrusted);

    /// <summary>Wartet auf die Instanz-Sperre; eine abgestürzte Instanz hinterlässt sie verlassen, dann gehört sie uns.</summary>
    internal static bool WaitForMutex(Mutex mutex, TimeSpan timeout)
    {
        try
        {
            return mutex.WaitOne(timeout);
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
    }

    /// <summary>„--hintergrund“: ohne Fenster und Infobereich, Protokoll im Maschinenordner (nur wenn er abgesichert ist).</summary>
    private void RunInBackground(SettingsLocation settings)
    {
        if (settings.IsMachine) LogPath = Path.Combine(settings.Folder, LogFileName);
        _background = new BackgroundMode(Dispatcher, Log);
        _background.ExitRequested += exitCode =>
        {
            _background.Stop();
            ExitWith(exitCode);
        };
        try
        {
            if (_background.Start(settings)) return;
        }
        catch (Exception ex)
        {
            // Ohne Fenster bliebe sonst ein Prozess stehen, der nichts tut; Exit-Code 1 steht im Verlauf der Aufgabenplanung.
            Log("Hintergrund startet nicht: " + ex);
        }
        _background.Stop();
        ExitWith(1);
    }

    private void ExitWith(int exitCode)
    {
        Environment.ExitCode = exitCode;
        Shutdown(exitCode);
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        _systemShuttingDown = e.ReasonSessionEnding == ReasonSessionEnding.Shutdown;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        bool handBack = HandsBackOnExit();
        // Die Pipe zuerst schließen, damit der Hintergrund sie gleich übernehmen kann.
        if (handBack) _bridge?.Stop();
        // Sicherheitsnetz: Paketumleitung immer beenden, sonst wäre Verkehr blockiert.
        try { _controller?.Dispose(); } catch { }
        _background?.Stop();
        _tray?.Dispose();
        try { _mutex?.ReleaseMutex(); } catch { }
        if (handBack) StartBackgroundTask();
        base.OnExit(e);
    }

    /// <summary>
    /// Endet die Oberfläche ohne „Beenden“ (Abmelden, etwa zurück ins Konto „Konsole“), muss der Hintergrund trotzdem wieder
    /// übernehmen, sonst bliebe Jarvis bis zum Neustart ohne VPN. Beim Herunterfahren übernimmt der nächste Systemstart.
    /// </summary>
    private bool HandsBackOnExit() => _controller != null && !_exiting && !_systemShuttingDown && FindSettings().IsMachine;

    /// <summary>Stürzt die Oberfläche ab, übernimmt der Hintergrund; die Instanz-Sperre wird mit dem Prozess frei.</summary>
    private void OnCrash(object sender, UnhandledExceptionEventArgs e)
    {
        Crash("Hintergrund", e.ExceptionObject?.ToString() ?? "unbekannt");
        if (_controller != null && !_exiting && FindSettings().IsMachine) StartBackgroundTask();
    }

    /// <summary>Absturz festhalten: absturz.log mit Version und Windows-Version, zusätzlich im normalen Protokoll.</summary>
    private static void Crash(string source, string details)
    {
        Log(details);
        if (LogOverride == null)
            RatioVPN.Core.Diagnostics.CrashReport.Append(Path.GetDirectoryName(LogPath)!, MainViewModel.AppVersion, MainViewModel.WindowsVersion, source, details);
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        ReportUiError(e.Exception);
        e.Handled = true;
    }

    /// <summary>Fehler im UI-Thread festhalten und weiterlaufen; die Verbindung hängt nicht am Fenster.</summary>
    private void ReportUiError(Exception error)
    {
        if (_background != null)
        {
            // Als SYSTEM ohne Fenster sieht niemand eine Meldung.
            Crash("Hintergrundmodus", error.ToString());
            return;
        }
        Crash("Oberfläche", error.ToString());
        var text = CrashReport.IsFontFileMissing(error)
            ? L.T("app.fontMissing", LogPath)
            : L.T("app.unexpected", error.Message, LogPath);
        MessageBox.Show(text, "Ratio VPN", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    /// <summary>Ersetzt das Protokoll (z. B. im Vorschau-Werkzeug: nie in die echte fehler.log schreiben).</summary>
    public static Action<string>? LogOverride { get; set; }

    public static void Log(string text)
    {
        if (LogOverride != null) { LogOverride(text); return; }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {text}{Environment.NewLine}");
        }
        catch { }
    }
}
