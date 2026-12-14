using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using RatioConsole.App.Pages;
using RatioConsole.App.Services;
using RatioConsole.App.Shell;
using RatioConsole.App.Theme;
using RatioConsole.Core.Browser;
using RatioConsole.Core.Diagnostics;

namespace RatioConsole.App.Browser;

/// <summary>
/// Hält die eingebauten Fenster von WebView2 fern: Speichern unter, Downloads, HTTP-Anmeldung und Dialoge der Seite.
/// Sie gingen vor der Konsole auf, nähmen ihr den Fokus und ließen sich mit dem Controller nicht schließen; confirm und
/// prompt kommen deshalb als Blatt der Konsole, alles andere unterbleibt. Die Dateiauswahl sperrt ein Seitenskript.
/// </summary>
internal sealed class NativeDialogGuard(ConsoleContext context, Func<int, bool> isTabVisible)
{
    /// <summary>„Speichern unter“, „Bild speichern unter“, „Link speichern unter“ … öffnen alle den Windows-Dialog.</summary>
    private const string SaveItemPrefix = "save";

    /// <summary>Weitere Einträge des Kontextmenüs, die ein Windows-Fenster öffnen (Drucken, Emoji-Auswahl, Teilen).</summary>
    private static readonly HashSet<string> BlockedMenuItems = new(StringComparer.Ordinal) { "print", "emoji", "share" };

    public void Attach(CoreWebView2 core, int tabId)
    {
        core.Settings.AreDefaultScriptDialogsEnabled = false;
        core.ScriptDialogOpening += (_, e) => OnScriptDialog(tabId, e);
        core.ContextMenuRequested += (_, e) => RemoveDialogItems(e.MenuItems);
        core.SaveAsUIShowing += (_, e) => e.Cancel = true;
        core.DownloadStarting += (_, e) => OnDownload(e);
        // Mit Handled bleibt die Download-Liste zu; geht sie doch auf (Tastenkürzel), schließt sie sofort wieder.
        core.IsDefaultDownloadDialogOpenChanged += (_, _) =>
        {
            if (core.IsDefaultDownloadDialogOpen) core.CloseDefaultDownloadDialog();
        };
        core.BasicAuthenticationRequested += (_, e) => OnAuthentication(e);
    }

    /// <summary>Das Seitenskript hat eine Dateiauswahl verhindert; im Hintergrund bleibt es still.</summary>
    public void OnFilePickerBlocked(int tabId)
    {
        if (isTabVisible(tabId)) context.Navigator.ShowToast("Hochladen ist im Browser aus", Icons.Folder, ToastKind.Warning);
    }

    private static void RemoveDialogItems(IList<CoreWebView2ContextMenuItem> items)
    {
        for (int i = items.Count - 1; i >= 0; i--)
        {
            string name = items[i].Name;
            if (name.StartsWith(SaveItemPrefix, StringComparison.Ordinal) || BlockedMenuItems.Contains(name)) items.RemoveAt(i);
        }
    }

    /// <summary>Die Download-Liste könnte die Datei öffnen oder den Ordner zeigen, beides an Ratio VPN vorbei.</summary>
    private void OnDownload(CoreWebView2DownloadStartingEventArgs e)
    {
        e.Cancel = true;
        e.Handled = true;
        context.Log.Write("Browser: Download abgebrochen");
        context.Navigator.ShowToast("Downloads sind im Browser aus", Icons.Download, ToastKind.Warning);
    }

    /// <summary>Der Anmeldedialog von WebView2 braucht eine echte Tastatur; ohne Antwort zeigt die Seite ihren Fehler.</summary>
    private void OnAuthentication(CoreWebView2BasicAuthenticationRequestedEventArgs e)
    {
        e.Cancel = true;
        context.Log.Write("Browser: HTTP-Anmeldung abgelehnt");
    }

    /// <summary>Ohne Antwort gelten alert und Dialoge unsichtbarer Tabs als abgebrochen; das Skript der Seite läuft weiter.</summary>
    private void OnScriptDialog(int tabId, CoreWebView2ScriptDialogOpeningEventArgs e)
    {
        switch (e.Kind)
        {
            case CoreWebView2ScriptDialogKind.Beforeunload:
                // Eine Seite darf das Verlassen nicht verhindern, sonst bliebe man auf ihr hängen.
                e.Accept();
                break;
            case CoreWebView2ScriptDialogKind.Confirm when isTabVisible(tabId):
                AskConfirm(e);
                break;
            case CoreWebView2ScriptDialogKind.Prompt when isTabVisible(tabId):
                AskText(e);
                break;
        }
    }

    private void AskConfirm(CoreWebView2ScriptDialogOpeningEventArgs e)
    {
        var answer = new DialogAnswer(e, context.Log);
        string question = PageDialogText.TitleFor(e.Message);
        var sheet = new ConfirmSheet(context, question,
            onYes: () => AnswerAndClose(answer, isAccepted: true),
            onNo: () => AnswerAndClose(answer, isAccepted: false));
        // Home oder ein anderes Blatt schließen das Blatt ohne Antwort; die Seite darf nicht ewig warten.
        sheet.Unloaded += (_, _) => answer.Finish(isAccepted: false);
        context.Navigator.ShowSheet(sheet);
    }

    private void AskText(CoreWebView2ScriptDialogOpeningEventArgs e)
    {
        var answer = new DialogAnswer(e, context.Log);
        var request = new TextPromptRequest(PageDialogText.TitleFor(e.Message), e.DefaultText ?? "", IsPassword: false,
            text => answer.Finish(isAccepted: text is not null, text));
        context.Navigator.ShowSheet(new TextPromptSheet(context, request));
    }

    private void AnswerAndClose(DialogAnswer answer, bool isAccepted)
    {
        answer.Finish(isAccepted);
        context.Navigator.CloseSheet();
    }

    /// <summary>Antwortet genau einmal; bis dahin wartet das Skript der Seite.</summary>
    private sealed class DialogAnswer
    {
        private readonly CoreWebView2ScriptDialogOpeningEventArgs _args;
        private readonly CoreWebView2Deferral _deferral;
        private readonly FileLog _log;
        private bool _isDone;

        public DialogAnswer(CoreWebView2ScriptDialogOpeningEventArgs args, FileLog log)
        {
            _args = args;
            _deferral = args.GetDeferral();
            _log = log;
        }

        public void Finish(bool isAccepted, string? text = null)
        {
            if (_isDone) return;
            _isDone = true;
            try
            {
                if (text is not null) _args.ResultText = text;
                if (isAccepted) _args.Accept();
                _deferral.Complete();
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException)
            {
                // Wurde der Tab inzwischen geschlossen, wartet kein Skript mehr auf die Antwort.
                _log.Write($"Browser: Antwort auf einen Dialog der Seite verworfen: {ex.Message}");
            }
        }
    }
}
