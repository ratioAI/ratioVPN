using System.Collections.Generic;
using RatioConsole.Core.Display;

namespace RatioConsole.App.Services;

/// <summary>
/// Modi des Hauptanzeigegeräts. Ein neuer Modus gilt erst zur Probe und wird erst nach „Behalten“ dauerhaft, damit ein
/// Beamer, der den Modus nicht kann, nach einem Absturz oder Neustart wieder ein Bild zeigt.
/// </summary>
public interface IDisplayModes
{
    IReadOnlyList<DisplayMode> List();

    DisplayMode? Current();

    /// <summary>Schaltet zur Probe um, ohne den Modus zu speichern.</summary>
    bool ApplyTemporarily(DisplayMode mode);

    /// <summary>Speichert den gerade erprobten Modus für die nächsten Anmeldungen.</summary>
    bool Keep(DisplayMode mode);

    /// <summary>Zurück zum gespeicherten Modus.</summary>
    void Revert();
}
