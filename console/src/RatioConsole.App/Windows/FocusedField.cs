using System;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using RatioConsole.Core.Diagnostics;

namespace RatioConsole.App.Windows;

/// <summary>Fragt über UI Automation nach dem Feld mit dem Tastaturfokus, auch in anderen Programmen.</summary>
public static class FocusedField
{
    /// <summary>
    /// Nicht auf dem UI-Thread rufen: UI Automation wartet auf das Zielprogramm und, liegt der Fokus in der Konsole
    /// selbst, auf genau diesen Thread. Programme, die ihr Passwortfeld nicht melden, ergeben false.
    /// </summary>
    public static bool IsPassword(FileLog log)
    {
        try
        {
            return AutomationElement.FocusedElement?.Current.IsPassword == true;
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException
            or TimeoutException or UnauthorizedAccessException)
        {
            log.Write($"Fokussiertes Feld nicht lesbar: {ex.Message}");
            return false;
        }
    }
}
