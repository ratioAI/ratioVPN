using System.Text.Json;

namespace RatioConsole.Core.Browser;

/// <summary>Ein Textfeld der Seite hat den Fokus bekommen (IsActive) oder verloren.</summary>
public readonly record struct TextFocusMessage(bool IsActive, bool IsPassword);

/// <summary>
/// Skript, das in jede Seite eingespielt wird: Es meldet über chrome.webview.postMessage, wenn ein Textfeld den Fokus
/// bekommt oder verliert, damit die Bildschirmtastatur auf- und zugeht. Jede Seite kann solche Nachrichten fälschen;
/// sie öffnen deshalb nur die Tastatur und lösen sonst nichts aus.
/// </summary>
public static class PageScripts
{
    public const string TextFocusType = "textfocus";

    /// <summary>
    /// Wechselt der Fokus direkt in ein anderes Textfeld, unterbleibt die Meldung „verloren“, damit die Tastatur nicht
    /// flackert. Wird die Seite wegen der Tastatur kleiner, rollt das Feld wieder ins Bild.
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

    /// <summary>Liest eine Nachricht der Seite; alles außer einer gültigen „textfocus“-Nachricht ergibt null.</summary>
    public static TextFocusMessage? ReadTextFocus(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String || type.GetString() != TextFocusType) return null;
            if (ReadFlag(root, "active") is not { } isActive || ReadFlag(root, "password") is not { } isPassword) return null;
            return new TextFocusMessage(isActive, isPassword);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool? ReadFlag(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : null;
}
