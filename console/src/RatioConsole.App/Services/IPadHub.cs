using System;
using System.Collections.Generic;
using RatioConsole.Core.Input;

namespace RatioConsole.App.Services;

/// <summary>Verbundene Controller und ihre Eingaben, so wie Seiten und Leiste sie brauchen.</summary>
public interface IPadHub
{
    IReadOnlyList<PadInfo> Pads { get; }

    /// <summary>Bauart des zuletzt benutzten Controllers; bestimmt die Beschriftung der Hinweise.</summary>
    PadFamily PrimaryFamily { get; }

    /// <summary>Kommt auf dem UI-Thread.</summary>
    event Action? PadsChanged;

    /// <summary>Aktion eines Controllers (Spieler, Aktion, Wiederholung). Kommt auf dem UI-Thread.</summary>
    event Action<int, UiAction, bool>? ActionPressed;

    /// <summary>Taste gedrückt (true) oder losgelassen; für Seiten, die Halten brauchen. Kommt auf dem UI-Thread.</summary>
    event Action<int, PadButton, bool>? ButtonChanged;

    /// <summary>Aktuelle Stickstellungen, zusammengefasst über alle Controller.</summary>
    StickState ReadSticks();
}
