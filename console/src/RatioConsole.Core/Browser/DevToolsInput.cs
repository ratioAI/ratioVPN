using System.Text.Json;
using System.Text.Json.Serialization;
using RatioConsole.Core.Input;

namespace RatioConsole.Core.Browser;

/// <summary>Tasten, die die Konsole in eine Seite schickt.</summary>
public enum PageKey
{
    Backspace,
    Enter,
    Tab,
    Escape,
    Left,
    Up,
    Right,
    Down,
}

/// <summary>
/// Parameter für die Eingabe über das DevTools-Protokoll (Input.insertText, Input.dispatchKeyEvent). So kommt Text in
/// jedes Feld, auch wenn die Seite gerade nicht den Windows-Fokus hat.
/// </summary>
public static class DevToolsInput
{
    public const string InsertTextMethod = "Input.insertText";
    public const string DispatchKeyEventMethod = "Input.dispatchKeyEvent";

    private static readonly JsonSerializerOptions Options = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>Taste mit Namen, Code und virtuellem Tastencode; nur Enter erzeugt ein Zeichen.</summary>
    private sealed record KeyDefinition(string Key, string Code, int VirtualKey, string? Text = null);

    private static readonly Dictionary<PageKey, KeyDefinition> Keys = new()
    {
        [PageKey.Backspace] = new("Backspace", "Backspace", 8),
        [PageKey.Tab] = new("Tab", "Tab", 9),
        [PageKey.Enter] = new("Enter", "Enter", 13, "\r"),
        [PageKey.Escape] = new("Escape", "Escape", 27),
        [PageKey.Left] = new("ArrowLeft", "ArrowLeft", 37),
        [PageKey.Up] = new("ArrowUp", "ArrowUp", 38),
        [PageKey.Right] = new("ArrowRight", "ArrowRight", 39),
        [PageKey.Down] = new("ArrowDown", "ArrowDown", 40),
    };

    public static string InsertTextParameters(string text) => JsonSerializer.Serialize(new { text });

    /// <summary>
    /// Drücken und Loslassen. Ohne Zeichen heißt das Drücken „rawKeyDown“, sonst „keyDown“ mit Text; nur so schickt
    /// Enter ein Formular ab und Pfeiltasten rollen die Seite.
    /// </summary>
    public static IReadOnlyList<string> KeyParameters(PageKey key)
    {
        var definition = Keys[key];
        string downType = definition.Text is null ? "rawKeyDown" : "keyDown";
        return
        [
            Serialize(downType, definition, definition.Text),
            Serialize("keyUp", definition, null),
        ];
    }

    public static PageKey ToPageKey(TextKey key) => key switch
    {
        TextKey.Backspace => PageKey.Backspace,
        TextKey.Enter => PageKey.Enter,
        TextKey.Left => PageKey.Left,
        TextKey.Right => PageKey.Right,
        _ => PageKey.Tab,
    };

    private static string Serialize(string type, KeyDefinition definition, string? text) => JsonSerializer.Serialize(new KeyEvent(
        type, definition.Key, definition.Code, definition.VirtualKey, definition.VirtualKey, text, text), Options);

    private sealed record KeyEvent(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("key")] string Key,
        [property: JsonPropertyName("code")] string Code,
        [property: JsonPropertyName("windowsVirtualKeyCode")] int WindowsVirtualKeyCode,
        [property: JsonPropertyName("nativeVirtualKeyCode")] int NativeVirtualKeyCode,
        [property: JsonPropertyName("text")] string? Text,
        [property: JsonPropertyName("unmodifiedText")] string? UnmodifiedText);
}
