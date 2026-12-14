using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using RatioConsole.App.Shell;
using RatioConsole.App.Theme;
using RatioConsole.Core.Browser;
using RatioConsole.Core.Vpn;

namespace RatioConsole.App.Pages;

/// <summary>Tabs öffnen, wechseln und schließen; neu verbinden und Land wechseln aus der Sperre.</summary>
public sealed partial class BrowserPage
{
    private void ShowBlankTab()
    {
        if (_tabs.Tabs.FirstOrDefault(t => t.IsBlank) is { } blank) _tabs.Select(blank.Id);
        else _tabs.Add();
    }

    private void LoadIntoBlankTab(string url, bool isTv)
    {
        var tab = _tabs.Active;
        _tabs.SetTv(tab.Id, isTv);
        LoadIntoActiveTab(url);
    }

    private void LoadIntoActiveTab(string url)
    {
        var tab = _tabs.Active;
        _tabs.Update(tab.Id, url, TabList.TitleFor(url));
        _deck?.Navigate(tab.Id, url);
    }

    private void OpenInNewTab(string url, bool isTv)
    {
        if (_tabs.Add(url, isTv) is null) ShowTabsFull();
    }

    private void OpenNewTab()
    {
        if (_tabs.Add() is null)
        {
            ShowTabsFull();
            return;
        }
        ActiveTabChanged();
    }

    private void ShowTabsFull() => Context.Navigator.ShowToast($"Höchstens {TabList.MaxTabs} Tabs", Icons.Tabs, ToastKind.Warning);

    private void ShowTabList()
    {
        CloseKeyboard();
        Context.Navigator.ShowSheet(new TabListSheet(Context, _tabs, SelectTab, CloseTab, OpenNewTab));
    }

    private void SelectTab(int tabId)
    {
        if (_tabs.Select(tabId)) ActiveTabChanged();
    }

    private void CloseTab(int tabId)
    {
        bool wasActive = tabId == _tabs.Active.Id;
        _deck?.Close(tabId);
        _tabs.Close(tabId);
        if (wasActive) ActiveTabChanged();
        else Refresh();
    }

    private void ActiveTabChanged()
    {
        LeaveField();
        CloseKeyboard();
        Refresh();
        if (_isShown) FocusView();
    }

    private async Task ReconnectAsync()
    {
        try
        {
            await _vpn.ReconnectAsync();
        }
        catch (Exception ex) when (ex is BridgeException or TimeoutException or IOException or ObjectDisposedException)
        {
            Context.Log.Write($"Browser: neu verbinden fehlgeschlagen: {ex.Message}");
            Context.Navigator.ShowToast(ReasonFor(ex), Icons.Shield, ToastKind.Warning);
        }
    }

    private string ReasonFor(Exception error) => error switch
    {
        BridgeDisabledException => BrowserGate.ReasonNotAllowed,
        BridgeException { Error: BridgeErrors.NoServer } => BrowserGate.ReasonNoServer(_vpn.Country),
        IOException => BrowserGate.ReasonNotRunning,
        _ => "Ratio VPN antwortet nicht",
    };

    /// <summary>Reihum durch die Länder, für die Ratio VPN Verbindungen hat.</summary>
    private void SelectNextCountry()
    {
        var countries = Context.Vpn.Connections.Select(c => c.Country).Where(BridgeMessages.IsCountryCode).Distinct().Order().ToList();
        if (countries.Count == 0) return;
        string next = countries[(countries.IndexOf(_vpn.Country) + 1) % countries.Count];
        if (next != _vpn.Country) _ = Context.Vpn.SelectCountryAsync(next);
    }
}
