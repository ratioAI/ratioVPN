using System;
using RatioConsole.Core.Input;

namespace RatioConsole.App.Services;

/// <summary>Empfänger für getippten Text: ein Feld im Browser, ein Feld der Konsole oder das Fenster im Vordergrund.</summary>
public interface ITextTarget
{
    void InsertText(string text);
    void SendKey(TextKey key);
}

/// <summary>Bitte um eine Texteingabe (z. B. WLAN-Passwort); Done bekommt null bei Abbruch.</summary>
public sealed record TextPromptRequest(string Title, string InitialText, bool IsPassword, Action<string?> Done);
