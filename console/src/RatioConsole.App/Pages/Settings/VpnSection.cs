using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using RatioConsole.App.Controls;
using RatioConsole.App.Services;
using RatioConsole.App.Theme;
using RatioConsole.Core.Settings;
using RatioConsole.Core.Vpn;

namespace RatioConsole.App.Pages.Settings;

/// <summary>
/// VPN: Land für Browser und obere Leiste, Status, Tunnel und IP, Kill-Switch von Ratio VPN. Ausschalten des Kill-Switch
/// braucht eine Bestätigung, weil danach Programme ohne Tunnel direkt ins Netz gehen.
/// </summary>
public sealed class VpnSection : SettingsSection
{
    private const string MissingInfo = "Ratio VPN muss auf diesem PC installiert sein und laufen; setup-console.ps1 richtet den Hintergrundmodus ein.";
    private const string DisabledInfo = "In Ratio VPN unter Einstellungen „Ratio Console erlauben“ einschalten.";
    private const string KillSwitchInfo = "Fällt der Tunnel aus, sperrt Ratio VPN das Netz für zugewiesene Programme, statt sie direkt ins Netz zu lassen.";
    private const int CountryCodeLength = 2;

    public VpnSection(ConsoleContext context) : base(context)
    {
    }

    public override string Title => "VPN";
    public override string Glyph => Icons.Shield;

    public override IEnumerable<SettingRow> BuildRows()
    {
        var current = Context.Vpn.Current;
        switch (current.State)
        {
            case VpnState.Unavailable:
                yield return SettingRow.Info("vpn:state", "Ratio VPN nicht erreichbar", null).WithInfo(MissingInfo);
                yield break;
            case VpnState.Disabled:
                yield return SettingRow.Info("vpn:state", "Ratio Console nicht erlaubt", null).WithInfo(DisabledInfo);
                yield break;
        }
        yield return CountryRow(current);
        yield return SettingRow.Info("vpn:status", "Status", StateText(current.State)).WithInfo(current.Problem);
        yield return SettingRow.Info("vpn:tunnel", "Tunnel", current.TunnelName ?? "–");
        yield return SettingRow.Info("vpn:ip", "IP-Adresse", current.PublicIp ?? "–");
        yield return SettingRow.Toggle("vpn:killswitch", "Kill-Switch", () => Context.Vpn.KillSwitch, SetKillSwitch).WithInfo(KillSwitchInfo);
    }

    protected override void OnActivated() => Context.Vpn.Changed += RaiseRowsChanged;

    protected override void OnDeactivated() => Context.Vpn.Changed -= RaiseRowsChanged;

    private SettingRow CountryRow(VpnSnapshot current)
    {
        string selected = current.Country.ToUpperInvariant();
        var countries = Context.Vpn.Connections
            .Select(c => c.Country.ToUpperInvariant())
            .Append(selected)
            .Where(IsCountryCode)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();
        if (countries.Count == 0) return SettingRow.Info("vpn:country", "Land", "–");
        var list = new ChoiceList<string>(countries, countries.IndexOf(selected));
        var choice = new SettingChoice<string>(list, code => code, code => _ = SelectCountryAsync(code)) { Image = FlagImages.For };
        return SettingRow.Choice("vpn:country", "Land", choice);
    }

    /// <summary>Länder kommen von Ratio VPN über die Pipe; nur zwei Buchstaben werden angezeigt und weitergegeben.</summary>
    private static bool IsCountryCode(string code) => code.Length == CountryCodeLength && code.All(char.IsAsciiLetter);

    private static string StateText(VpnState state) => state switch
    {
        VpnState.Connected => "Verbunden",
        VpnState.Connecting => "Verbindet …",
        VpnState.Down => "Getrennt",
        _ => "Unbekannt",
    };

    private void SetKillSwitch(bool isOn)
    {
        if (isOn)
        {
            _ = ChangeKillSwitchAsync(true);
            return;
        }
        var navigator = Context.Navigator;
        navigator.ShowSheet(new ConfirmSheet(Context, "Kill-Switch ausschalten?",
            onYes: () =>
            {
                navigator.CloseSheet();
                _ = ChangeKillSwitchAsync(false);
            },
            onNo: navigator.CloseSheet));
    }

    private async Task SelectCountryAsync(string country)
    {
        try
        {
            await Context.Vpn.SelectCountryAsync(country);
        }
        catch (Exception ex)
        {
            // Die Pipe meldet Fehler mit eigenen Typen (Zeitüberschreitung, Freigabe aus, Verbindung weg); hier zählt nur: nicht gewechselt.
            Context.Log.Write($"Land {country} nicht gewählt: {ex.Message}");
            ShowError("Land nicht gewechselt", Icons.Shield);
        }
        RaiseRowsChanged();
    }

    private async Task ChangeKillSwitchAsync(bool isOn)
    {
        try
        {
            await Context.Vpn.SetKillSwitchAsync(isOn);
        }
        catch (Exception ex)
        {
            // Wie beim Land: welcher Pipe-Fehler es war, steht im Protokoll; die Zeile zeigt danach wieder den echten Zustand.
            Context.Log.Write($"Kill-Switch nicht geändert: {ex.Message}");
            ShowError("Kill-Switch nicht geändert", Icons.Shield);
        }
        RaiseRowsChanged();
    }
}
