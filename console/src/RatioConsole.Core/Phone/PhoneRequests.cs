using System.Text;
using System.Text.Json;
using RatioConsole.Core.Input;

namespace RatioConsole.Core.Phone;

/// <summary>
/// Liest die JSON-Körper der Handy-Seite. Alles, was nicht genau passt, ergibt null; der Server antwortet dann
/// mit einem Fehler, statt etwas zu raten.
/// </summary>
public static class PhoneRequests
{
    public const string JsonMediaType = "application/json";

    /// <summary>{"code":"123456"} mit genau sechs Ziffern.</summary>
    public static string? ReadCode(string json)
    {
        var code = ReadString(json, "code");
        if (code is null || code.Length != PairingCode.Digits || !code.All(char.IsAsciiDigit)) return null;
        return code;
    }

    /// <summary>{"text":"…"}; Steuerzeichen werden entfernt, weil Zeilenumbrüche im Zielfeld wie Enter wirken könnten.</summary>
    public static string? ReadText(string json)
    {
        var text = ReadString(json, "text");
        if (text is null) return null;
        var clean = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            if (!char.IsControl(c)) clean.Append(c);
        }
        return clean.ToString();
    }

    /// <summary>{"key":"backspace"} oder {"key":"enter"}.</summary>
    public static TextKey? ReadKey(string json) => ReadString(json, "key") switch
    {
        "backspace" => TextKey.Backspace,
        "enter" => TextKey.Enter,
        _ => null,
    };

    /// <summary>Nur JSON; das zwingt Browser bei fremden Seiten zu einer Vorabfrage, die der Server nie erlaubt.</summary>
    public static bool IsJsonContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType)) return false;
        var mediaType = contentType.Split(';')[0].Trim();
        return string.Equals(mediaType, JsonMediaType, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Ein mitgeschickter Origin muss zur angefragten Adresse passen; ohne Origin entscheidet allein das Token.</summary>
    public static bool IsSameOrigin(string? origin, string? host)
    {
        if (origin is null) return true;
        if (string.IsNullOrEmpty(host) || !Uri.TryCreate(origin, UriKind.Absolute, out var uri)) return false;
        return uri.Scheme == Uri.UriSchemeHttp && string.Equals(uri.Authority, host, StringComparison.OrdinalIgnoreCase);
    }

    private static string? ReadString(string json, string property)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
            if (!document.RootElement.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.String) return null;
            return value.GetString();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
