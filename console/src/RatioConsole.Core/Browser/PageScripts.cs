using System.Text.Json;

namespace RatioConsole.Core.Browser;

/// <summary>Ein Textfeld der Seite hat den Fokus bekommen (IsActive) oder verloren.</summary>
public readonly record struct TextFocusMessage(bool IsActive, bool IsPassword);

/// <summary>
/// Skripte, die in jede Seite eingespielt werden, und ihre Nachrichten über chrome.webview.postMessage. Jede Seite kann
/// solche Nachrichten fälschen; sie öffnen deshalb nur die Tastatur oder zeigen eine Meldung und lösen sonst nichts aus.
/// </summary>
public static class PageScripts
{
    public const string TextFocusType = "textfocus";
    public const string FilePickerType = "filepicker";

    /// <summary>
    /// Meldet „textfocus“, wenn ein Textfeld den Fokus bekommt oder verliert, damit die Bildschirmtastatur auf- und
    /// zugeht. Wechselt der Fokus direkt in ein anderes Textfeld, unterbleibt „verloren“, damit die Tastatur nicht
    /// flackert; wird die Seite wegen der Tastatur kleiner, rollt das Feld wieder ins Bild.
    /// </summary>
    public const string FocusReporter = """
        (() => {
          const textTypes = ['text', 'search', 'email', 'url', 'tel', 'password', 'number'];
          const isText = el => !!el && !el.disabled && !el.readOnly && (el.isContentEditable || el.tagName === 'TEXTAREA'
            || (el.tagName === 'INPUT' && textTypes.includes(el.type)));
          const origin = e => (e.composedPath && e.composedPath()[0]) || e.target;
          const post = (active, el) => window.chrome && chrome.webview
            && chrome.webview.postMessage({ type: 'textfocus', active: active, password: !!el && el.type === 'password' });
          document.addEventListener('focusin', e => { const el = origin(e); if (isText(el)) post(true, el); }, true);
          document.addEventListener('focusout', e => {
            const el = origin(e);
            if (isText(el) && !isText(e.relatedTarget)) post(false, el);
          }, true);
          window.addEventListener('resize', () => {
            const el = document.activeElement;
            if (isText(el)) el.scrollIntoView({ block: 'nearest' });
          });
        })();
        """;

    /// <summary>
    /// Verhindert jede Dateiauswahl: Sie öffnet einen Windows-Dialog vor der Konsole, der dem Fenster den Fokus nimmt und
    /// sich mit dem Controller nicht schließen lässt. Erfasst werden Klicks (auch über ein Label), click() und showPicker()
    /// an Dateifeldern sowie die File-System-Access-Dialoge; jeder Versuch meldet „filepicker“.
    /// </summary>
    public const string FilePickerBlocker = """
        (() => {
          const isFileInput = el => !!el && el.tagName === 'INPUT' && el.type === 'file';
          const report = () => window.chrome && chrome.webview && chrome.webview.postMessage({ type: 'filepicker' });
          document.addEventListener('click', e => {
            const el = (e.composedPath && e.composedPath()[0]) || e.target;
            if (!isFileInput(el)) return;
            e.preventDefault();
            report();
          }, true);
          const click = HTMLInputElement.prototype.click;
          HTMLInputElement.prototype.click = function () { if (isFileInput(this)) report(); else click.call(this); };
          const showPicker = HTMLInputElement.prototype.showPicker;
          HTMLInputElement.prototype.showPicker = function () { if (isFileInput(this)) report(); else showPicker.call(this); };
          const refuse = () => { report(); return Promise.reject(new DOMException('Dateiauswahl ist aus', 'AbortError')); };
          window.showOpenFilePicker = window.showSaveFilePicker = window.showDirectoryPicker = refuse;
        })();
        """;

    /// <summary>Liest eine Nachricht der Seite; alles außer einer gültigen „textfocus“-Nachricht ergibt null.</summary>
    public static TextFocusMessage? ReadTextFocus(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (ReadType(root) != TextFocusType) return null;
            if (ReadFlag(root, "active") is not { } isActive || ReadFlag(root, "password") is not { } isPassword) return null;
            return new TextFocusMessage(isActive, isPassword);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Hat das Skript eine Dateiauswahl verhindert?</summary>
    public static bool IsFilePickerBlocked(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return ReadType(document.RootElement) == FilePickerType;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string? ReadType(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String
            ? type.GetString()
            : null;

    private static bool? ReadFlag(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : null;
}
