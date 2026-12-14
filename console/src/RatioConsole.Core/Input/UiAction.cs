namespace RatioConsole.Core.Input;

/// <summary>Bedeutung eines Tastendrucks in der Oberfläche, unabhängig von der Belegung.</summary>
public enum UiAction
{
    Up,
    Down,
    Left,
    Right,
    Confirm,
    Back,
    /// <summary>X: Kontextblatt, im Browser die Tastatur.</summary>
    Options,
    /// <summary>Y: Suchen, im Browser das Suchfeld.</summary>
    Search,
    /// <summary>Plus: Menü.</summary>
    Menu,
    /// <summary>Minus: Infotext hinter dem ⓘ.</summary>
    Info,
    PageLeft,
    PageRight,
    TriggerLeft,
    TriggerRight,
    Home,
    Capture,
    LeftStickPress,
    RightStickPress,
}

public static class UiActions
{
    public static bool IsDirection(this UiAction action) =>
        action is UiAction.Up or UiAction.Down or UiAction.Left or UiAction.Right;
}
