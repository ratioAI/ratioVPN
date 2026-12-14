namespace RatioConsole.Core.Input;

/// <summary>
/// Taste nach ihrer Lage am Controller, so wie SDL3 sie meldet. Auf einem Switch-Controller liegt
/// das aufgedruckte A rechts (<see cref="East"/>) und das B unten (<see cref="South"/>).
/// </summary>
public enum PadButton
{
    South,
    East,
    West,
    North,
    Minus,
    Plus,
    Home,
    Capture,
    LeftStick,
    RightStick,
    L,
    R,
    ZL,
    ZR,
    DPadUp,
    DPadDown,
    DPadLeft,
    DPadRight,
}

/// <summary>Bauart des Controllers; bestimmt nur die Beschriftung in den Tastenhinweisen.</summary>
public enum PadFamily
{
    Nintendo,
    Xbox,
    PlayStation,
    Other,
}
