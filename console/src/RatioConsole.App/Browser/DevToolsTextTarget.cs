using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using RatioConsole.App.Services;
using RatioConsole.Core.Browser;
using RatioConsole.Core.Diagnostics;
using RatioConsole.Core.Input;

namespace RatioConsole.App.Browser;

/// <summary>
/// Tippt über das DevTools-Protokoll in die Seite eines Tabs. Das wirkt in jedem Feld und unabhängig davon, welches
/// Fenster gerade den Windows-Fokus hat. Muss auf dem UI-Thread benutzt werden.
/// </summary>
internal sealed class DevToolsTextTarget : ITextTarget
{
    private readonly CoreWebView2 _core;
    private readonly FileLog _log;

    public DevToolsTextTarget(CoreWebView2 core, FileLog log)
    {
        _core = core;
        _log = log;
    }

    public void InsertText(string text) => _ = CallAsync(DevToolsInput.InsertTextMethod, DevToolsInput.InsertTextParameters(text));

    public void SendKey(TextKey key) => Press(DevToolsInput.ToPageKey(key));

    /// <summary>Drücken und Loslassen; die Aufrufe gehen in dieser Reihenfolge an die Seite.</summary>
    public void Press(PageKey key)
    {
        foreach (var parameters in DevToolsInput.KeyParameters(key)) _ = CallAsync(DevToolsInput.DispatchKeyEventMethod, parameters);
    }

    private async Task CallAsync(string method, string parameters)
    {
        try
        {
            await _core.CallDevToolsProtocolMethodAsync(method, parameters);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException)
        {
            // Ein geschlossener Tab oder eine abgestürzte Seite nimmt nichts mehr an; der Rest der Konsole läuft weiter.
            _log.Write($"Browser: {method} fehlgeschlagen: {ex.Message}");
        }
    }
}
