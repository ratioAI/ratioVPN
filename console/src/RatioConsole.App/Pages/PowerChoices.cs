using System.Collections.Generic;
using RatioConsole.App.Controls;
using RatioConsole.App.Theme;

namespace RatioConsole.App.Pages;

public enum PowerChoice
{
    ScreenOff,
    Restart,
    Shutdown,
    DesktopMode,
}

/// <summary>Die vier Knöpfe von Ein/Aus, gleich im Blatt auf dem Startbildschirm und im Overlay.</summary>
public static class PowerChoices
{
    public const double TileGap = 24;

    public static IReadOnlyList<PowerChoice> All { get; } =
        [PowerChoice.ScreenOff, PowerChoice.Restart, PowerChoice.Shutdown, PowerChoice.DesktopMode];

    public static Tile CreateTile(PowerChoice choice) => new()
    {
        Shape = TileShape.Square,
        Title = Title(choice),
        Glyph = choice switch
        {
            PowerChoice.ScreenOff => Icons.Moon,
            PowerChoice.Restart => Icons.Restart,
            PowerChoice.Shutdown => Icons.Power,
            _ => Icons.Desktop,
        },
    };

    public static string Title(PowerChoice choice) => choice switch
    {
        PowerChoice.ScreenOff => "Bildschirm aus",
        PowerChoice.Restart => "Neustart",
        PowerChoice.Shutdown => "Herunterfahren",
        _ => "Desktop-Modus",
    };

    /// <summary>Rückfrage vor dem Ausführen; null = sofort ausführen, weil nichts verloren geht.</summary>
    public static string? Question(PowerChoice choice) => choice switch
    {
        PowerChoice.Restart => "Neu starten?",
        PowerChoice.Shutdown => "Herunterfahren?",
        _ => null,
    };
}
