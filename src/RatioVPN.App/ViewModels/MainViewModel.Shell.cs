using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using RatioVPN.Core;
using RatioVPN.Core.Diagnostics;
using RatioVPN.Core.L10n;
using RatioVPN.Core.Settings;
using RatioVPN.Core.Update;
using RatioVPN.Core.WireGuard;

namespace RatioVPN.App;

/// <summary>Teile von 3.0: Updates, Sprache, Diagnose, Über, Ersteinrichtung.</summary>
public sealed partial class MainViewModel
{
    // ---------------- Über ----------------

    public static string AppVersion => SemVer.Of(typeof(MainViewModel).Assembly).ToString();
    public static string WindowsVersion => Environment.OSVersion.VersionString;

    public ICommand OpenProjectCommand { get; } = new RelayCommand(_ => OpenUrl(ProjectLinks.RepoUrl));
    public ICommand OpenLicensesCommand { get; } = new RelayCommand(_ =>
    {
        OpenPath(Path.Combine(AppContext.BaseDirectory, "LICENSE.txt"));
        OpenPath(Path.Combine(AppContext.BaseDirectory, "LICENSE-WinDivert.txt"));
        OpenPath(Path.Combine(AppContext.BaseDirectory, "LICENSE-flag-icons.txt"));
    });

    /// <summary>
    /// Öffnet eine https-Adresse im Standardbrowser. Über explorer.exe, damit der Browser nicht mit den
    /// Administratorrechten der App startet.
    /// </summary>
    internal static void OpenUrl(string url)
    {
        try
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) return;
            var psi = new System.Diagnostics.ProcessStartInfo("explorer.exe") { UseShellExecute = false };
            psi.ArgumentList.Add(u.AbsoluteUri);
            System.Diagnostics.Process.Start(psi)?.Dispose();
        }
        catch (Exception ex) { App.Log("Adresse öffnen: " + ex.Message); }
    }

    // ---------------- Sprache ----------------

    public IReadOnlyList<TunnelOption> LanguageOptions { get; } = new[]
    {
        new TunnelOption("", L.T("settings.languageSystem")),
        new TunnelOption(L.German, "Deutsch"),
        new TunnelOption(L.English, "English"),
    };

    private string? _languageAtStart;

    public string LanguageSetting
    {
        get => Controller.Settings.Ui.Language is L.German or L.English ? Controller.Settings.Ui.Language : "";
        set
        {
            var v = value is L.German or L.English ? value : "";
            if (Controller.Settings.Ui.Language == v) return;
            _languageAtStart ??= LanguageSetting;
            Controller.Settings.Ui.Language = v;
            Controller.SaveSettings();
            Raise();
            Raise(nameof(LanguageNeedsRestart));
        }
    }

    /// <summary>Sprache in dieser Sitzung umgestellt: wirkt erst nach dem Neustart.</summary>
    public bool LanguageNeedsRestart => _languageAtStart != null && _languageAtStart != LanguageSetting;

    // ---------------- Diagnose ----------------

    public ICommand ExportDiagnosticsCommand => new RelayCommand(_ => ExportDiagnostics());

    private void ExportDiagnostics()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = L.T("diagnostics.dialogTitle"),
            Filter = L.T("diagnostics.filter") + " (*.zip)|*.zip",
            FileName = $"RatioVPN-Diagnose-{DateTime.Now:yyyyMMdd-HHmm}.zip",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            var info = new DiagnosticsInfo(AppVersion, WindowsVersion, L.Language,
                Controller.Tunnels.Count, Controller.Tunnels.Count(t => Controller.IsEnabled(t.Id) && t.State == TunnelState.Connected),
                Controller.Settings.Rules.Count, Controller.Settings.AutoRules?.Count ?? 0,
                Controller.Settings.AutoPilot.Enabled, Controller.KillSwitch, Controller.CaptureError);
            DiagnosticsExport.Create(dialog.FileName, Path.GetDirectoryName(App.LogPath)!, info);
            MessageBox.Show(L.T("diagnostics.done", dialog.FileName), "Ratio VPN", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            App.Log("Diagnose: " + ex);
            MessageBox.Show(L.T("diagnostics.failed", ex.Message), "Ratio VPN", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ---------------- Ersteinrichtung ----------------

    private bool _showWelcome;
    /// <summary>Überlagerung „Willkommen“ für neue Nutzer (noch keine Verbindung, nie abgeschlossen).</summary>
    public bool ShowWelcome
    {
        get => _showWelcome;
        internal set
        {
            Set(ref _showWelcome, value);
            Raise(nameof(PageTitle));
            Raise(nameof(PageSubtitle));
        }
    }

    public string WelcomeImportedText => Tunnels.Count == 0 ? "" : "✓ " + L.T("welcome.step1Done", Tunnels.Count);

    public ICommand WelcomeImportCommand => new RelayCommand(_ =>
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.T("tunnels.pickTitle"),
            Filter = L.T("tunnels.pickFilter") + " (*.conf)|*.conf|" + L.T("common.allFiles") + " (*.*)|*.*",
            Multiselect = true,
        };
        if (dialog.ShowDialog() == true) ImportFiles(dialog.FileNames);
        Raise(nameof(WelcomeImportedText));
    });

    public ICommand WelcomeAssignCommand => new RelayCommand(_ => { FinishWelcome(); CurrentPage = Page.Programs; });
    public ICommand FinishWelcomeCommand => new RelayCommand(_ => FinishWelcome());

    private void FinishWelcome()
    {
        ShowWelcome = false;
        if (Controller.Settings.Ui.FirstRunDone) return;
        Controller.Settings.Ui.FirstRunDone = true;
        Controller.SaveSettings();
    }

    // ---------------- Updates ----------------

    private DispatcherTimer? _updateTimer;
    private UpdateOffer? _offer;
    private bool _updateBusy;
    private string _updateStatusText = "", _updateNotes = "";
    private bool _updateInstallable, _updateManual;

    /// <summary>Eine neue Version ist verfügbar (Versionsnummer) oder nicht mehr ("").</summary>
    public event Action<string>? UpdateOfferChanged;
    /// <summary>Der geprüfte Installer liegt bereit – die App startet ihn und beendet sich.</summary>
    public event Action<string, string>? InstallerReady;

    public string UpdateStatusText { get => _updateStatusText; private set => Set(ref _updateStatusText, value); }
    public string UpdateNotes { get => _updateNotes; private set => Set(ref _updateNotes, value); }
    public bool UpdateInstallable { get => _updateInstallable; private set => Set(ref _updateInstallable, value); }
    public bool UpdateManual { get => _updateManual; private set => Set(ref _updateManual, value); }

    public bool CheckUpdates
    {
        get => Controller.Settings.Ui.CheckUpdates;
        set
        {
            Controller.Settings.Ui.CheckUpdates = value;
            Controller.SaveSettings();
            Raise();
            if (value) _ = CheckForUpdateAsync(manual: false);
        }
    }

    public bool BetaUpdates
    {
        get => Controller.Settings.Ui.BetaUpdates;
        set
        {
            Controller.Settings.Ui.BetaUpdates = value;
            Controller.SaveSettings();
            Raise();
            if (CheckUpdates) _ = CheckForUpdateAsync(manual: false);
        }
    }

    public ICommand CheckUpdateCommand => new RelayCommand(async _ => await CheckForUpdateAsync(manual: true), _ => !_updateBusy);
    public ICommand InstallUpdateCommand => new RelayCommand(async _ => await InstallUpdateAsync(), _ => !_updateBusy && _offer != null);
    public ICommand OpenUpdatePageCommand => new RelayCommand(_ => OpenUrl(_offer?.PageUrl ?? ProjectLinks.ReleasesUrl));

    private void InitShell()
    {
        _showWelcome = FirstRun.ShouldShow(Controller.Settings);
        UpdateStatusText = L.T("update.current", AppVersion);
        if (_options.Updates == null) return;
        // Erste Prüfung kurz nach dem Start (blockiert ihn nicht), danach alle 24 Stunden
        _updateTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(10) };
        _updateTimer.Tick += async (_, _) =>
        {
            _updateTimer.Interval = TimeSpan.FromHours(24);
            if (CheckUpdates) await CheckForUpdateAsync(manual: false);
        };
        _updateTimer.Start();
    }

    private void StopShell() => _updateTimer?.Stop();

    /// <summary>
    /// Sucht nach einer neuen Version. Lädt nichts. „Gerade nicht möglich“ (offline, Ratenlimit) erscheint nur als
    /// Statuszeile in den Einstellungen – nie als Hinweisleiste oder Meldung.
    /// </summary>
    internal async Task CheckForUpdateAsync(bool manual)
    {
        var updates = _options.Updates;
        if (updates == null || _updateBusy) return;
        _updateBusy = true;
        if (manual) UpdateStatusText = L.T("update.checking");
        try
        {
            var check = await updates.CheckAsync(BetaUpdates);
            ApplyCheck(check, manual);
        }
        catch (Exception ex)
        {
            App.Log("Update-Prüfung: " + ex);
            if (manual) UpdateStatusText = L.T("update.unavailable");
        }
        finally
        {
            _updateBusy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private void ApplyCheck(UpdateCheck check, bool manual)
    {
        var before = _offer?.Manifest.Version.ToString() ?? "";
        switch (check.Status)
        {
            case UpdateStatus.Available:
            case UpdateStatus.NeedsManual:
                _offer = check.Offer;
                UpdateInstallable = check.Status == UpdateStatus.Available;
                UpdateManual = check.Status == UpdateStatus.NeedsManual;
                UpdateNotes = check.Offer!.Manifest.Notes(L.Language);
                UpdateStatusText = check.Status == UpdateStatus.Available
                    ? L.T("update.available", check.Offer.Manifest.Version, AppVersion)
                    : L.T("update.manual", check.Offer.Manifest.Version, AppVersion);
                break;
            case UpdateStatus.UpToDate:
                ClearOffer();
                UpdateStatusText = L.T("update.upToDate", AppVersion, DateTime.Now);
                break;
            case UpdateStatus.Rejected:
                ClearOffer();
                App.Log("Update abgelehnt: " + check.Problem);
                UpdateStatusText = L.T("update.rejected", ProblemText(check.Problem));
                break;
            default:
                App.Log("Update-Prüfung nicht möglich: " + check.Problem);
                // Ein bereits gefundenes Angebot bleibt stehen; sonst nur bei ausdrücklicher Suche etwas anzeigen
                if (_offer == null && (manual || check.Problem == UpdateProblem.NotConfigured)) UpdateStatusText = ProblemText(check.Problem);
                break;
        }
        var after = _offer?.Manifest.Version.ToString() ?? "";
        if (after != before) UpdateOfferChanged?.Invoke(after);
    }

    private void ClearOffer()
    {
        _offer = null;
        UpdateInstallable = false;
        UpdateManual = false;
        UpdateNotes = "";
    }

    private static string ProblemText(UpdateProblem p) => p switch
    {
        UpdateProblem.NotConfigured => L.T("update.notConfigured"),
        UpdateProblem.Offline => L.T("update.offline"),
        UpdateProblem.RateLimited => L.T("update.rateLimited"),
        UpdateProblem.NoRelease => L.T("update.noRelease"),
        UpdateProblem.BadSignature => L.T("update.reasonSignature"),
        UpdateProblem.BadHash => L.T("update.reasonHash"),
        UpdateProblem.BadInstallerSignature => L.T("update.reasonPublisher"),
        UpdateProblem.ForeignUrl => L.T("update.reasonUrl"),
        UpdateProblem.MissingFiles or UpdateProblem.BadManifest or UpdateProblem.VersionMismatch => L.T("update.reasonFiles"),
        UpdateProblem.DownloadFailed => L.T("update.reasonDownload"),
        _ => L.T("update.unavailable"),
    };

    private async Task InstallUpdateAsync()
    {
        var updates = _options.Updates;
        var offer = _offer;
        if (updates == null || offer == null || _updateBusy) return;
        _updateBusy = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            var answer = MessageBox.Show(L.T("update.confirm", offer.Manifest.Version), "Ratio VPN", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;
            var version = offer.Manifest.Version.ToString();
            UpdateStatusText = L.T("update.downloading", version, 0);
            int shown = 0;
            var progress = new Progress<double>(f =>
            {
                int percent = (int)(f * 100);
                if (percent == shown) return;
                shown = percent;
                UpdateStatusText = percent >= 100 ? L.T("update.verifying") : L.T("update.downloading", version, percent);
            });
            var dir = UpdateFolder.Create();
            var running = Environment.ProcessPath is { } self ? RatioVPN.Core.Windows.Authenticode.Inspect(self) : SignerInfo.Unsigned;
            var result = await Task.Run(() => updates.DownloadAsync(offer, dir, RatioVPN.Core.Windows.Authenticode.Inspect, running, progress));
            if (!result.Ok)
            {
                App.Log("Update abgelehnt: " + result.Problem);
                UpdateStatusText = L.T("update.rejected", ProblemText(result.Problem));
                return;
            }
            UpdateStatusText = L.T("update.starting");
            InstallerReady?.Invoke(result.InstallerPath!, offer.Manifest.Sha256);
        }
        catch (Exception ex)
        {
            App.Log("Update: " + ex);
            UpdateStatusText = L.T("update.rejected", L.T("update.reasonDownload"));
        }
        finally
        {
            _updateBusy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }
}
