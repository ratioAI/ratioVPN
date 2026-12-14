using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using RatioConsole.App.Controls;
using RatioConsole.App.Overlay;
using RatioConsole.App.Services;
using RatioConsole.App.Shell;
using RatioConsole.App.Theme;

namespace RatioConsole.App.Pages.Settings;

/// <summary>Netzwerk: WLANs in Reichweite, das verbundene oben. A verbindet, bei gesicherten Netzen nach dem Passwort.</summary>
public sealed class NetworkSection : SettingsSection
{
    private const double LockIconSize = 18;
    private const double LockGap = 12;
    private const string DeniedInfo =
        "Windows lässt Desktop-Apps nur mit Standortzugriff nach WLANs suchen. Im Desktop-Modus unter Einstellungen → " +
        "Datenschutz und Sicherheit → Standort den Standortdienst und „Desktop-Apps Zugriff auf Ihren Standort erlauben“ einschalten.";

    private readonly IWifiNetworks _wifi;
    private WifiScan? _scan;
    private bool _isScanning;

    public NetworkSection(ConsoleContext context, IWifiNetworks wifi) : base(context) => _wifi = wifi;

    public override string Title => "Netzwerk";
    public override string Glyph => Icons.Wifi;

    public override IEnumerable<SettingRow> BuildRows()
    {
        foreach (var row in NetworkRows()) yield return row;
        yield return SettingRow.Action("wifi:rescan", "Neu suchen", _isScanning ? "Läuft …" : null, "Suchen", () => _ = ScanAsync());
    }

    protected override void OnActivated() => _ = ScanAsync();

    private IEnumerable<SettingRow> NetworkRows()
    {
        if (_scan is null)
        {
            yield return SettingRow.Info("wifi:status", "WLAN", "Suche läuft …");
            yield break;
        }
        switch (_scan.Access)
        {
            case WifiAccess.Denied:
                yield return SettingRow.Info("wifi:status", "Kein Zugriff auf WLAN", null).WithInfo(DeniedInfo);
                yield break;
            case WifiAccess.Unavailable:
                yield return SettingRow.Info("wifi:status", "WLAN nicht verfügbar", null);
                yield break;
        }
        if (_scan.Networks.Count == 0) yield return SettingRow.Info("wifi:status", "Keine Netze gefunden", null);
        var ordered = _scan.Networks
            .OrderByDescending(n => n.IsConnected)
            .ThenByDescending(n => n.SignalBars)
            .ThenBy(n => n.Ssid, System.StringComparer.CurrentCultureIgnoreCase);
        foreach (var network in ordered) yield return NetworkRow(network);
    }

    private SettingRow NetworkRow(WifiNetwork network)
    {
        var key = "wifi:" + network.Ssid;
        var row = network.IsConnected
            ? SettingRow.Info(key, network.Ssid, "Verbunden")
            : SettingRow.Action(key, network.Ssid, null, "Verbinden", () => Connect(network));
        return row.WithAdornment(SignalLabel(network));
    }

    private static StackPanel SignalLabel(WifiNetwork network)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (network.IsSecured)
        {
            var lockIcon = OverlayParts.DimIcon(Icons.Lock, LockIconSize);
            lockIcon.Margin = new Thickness(0, 0, LockGap, 0);
            panel.Children.Add(lockIcon);
        }
        panel.Children.Add(new SignalBars(network.SignalBars));
        return panel;
    }

    private async Task ScanAsync()
    {
        if (_isScanning) return;
        _isScanning = true;
        RaiseRowsChanged();
        _scan = await _wifi.ScanAsync();
        _isScanning = false;
        RaiseRowsChanged();
    }

    /// <summary>Ein leeres Passwort verbindet ohne, dann nimmt Windows ein gespeichertes Profil.</summary>
    private void Connect(WifiNetwork network)
    {
        if (!network.IsSecured || Context.PromptText is not { } prompt)
        {
            _ = ConnectAsync(network, null);
            return;
        }
        prompt(new TextPromptRequest($"Passwort für {network.Ssid}", "", IsPassword: true, password =>
        {
            if (password is null) return;
            _ = ConnectAsync(network, password.Length == 0 ? null : password);
        }));
    }

    private async Task ConnectAsync(WifiNetwork network, string? password)
    {
        if (!await _wifi.ConnectAsync(network, password))
        {
            ShowError("Verbindung fehlgeschlagen", Icons.Wifi);
            return;
        }
        Context.Navigator.ShowToast($"Verbunden mit {network.Ssid}", Icons.Wifi, ToastKind.Success);
        await ScanAsync();
    }
}
