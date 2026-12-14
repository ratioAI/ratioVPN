namespace RatioConsole.Core.Input;

/// <summary>Nintendo: A (rechts) bestätigt. Xbox: die untere Taste bestätigt, A und B sind getauscht.</summary>
public enum ButtonLayout
{
    Nintendo,
    Xbox,
}

/// <summary>Übersetzt Tasten in Aktionen und zurück, damit Tastenhinweise die richtige Beschriftung zeigen.</summary>
public static class ButtonMap
{
    public static UiAction? ToAction(PadButton button, ButtonLayout layout) => button switch
    {
        PadButton.East => layout == ButtonLayout.Nintendo ? UiAction.Confirm : UiAction.Back,
        PadButton.South => layout == ButtonLayout.Nintendo ? UiAction.Back : UiAction.Confirm,
        PadButton.North => UiAction.Options,
        PadButton.West => UiAction.Search,
        PadButton.Plus => UiAction.Menu,
        PadButton.Minus => UiAction.Info,
        PadButton.Home => UiAction.Home,
        PadButton.Capture => UiAction.Capture,
        PadButton.L => UiAction.PageLeft,
        PadButton.R => UiAction.PageRight,
        PadButton.ZL => UiAction.TriggerLeft,
        PadButton.ZR => UiAction.TriggerRight,
        PadButton.LeftStick => UiAction.LeftStickPress,
        PadButton.RightStick => UiAction.RightStickPress,
        PadButton.DPadUp => UiAction.Up,
        PadButton.DPadDown => UiAction.Down,
        PadButton.DPadLeft => UiAction.Left,
        PadButton.DPadRight => UiAction.Right,
        _ => null,
    };

    /// <summary>Taste, die eine Aktion auslöst (für Hinweise); null, wenn keine Taste sie auslöst.</summary>
    public static PadButton? ToButton(UiAction action, ButtonLayout layout)
    {
        foreach (var button in Enum.GetValues<PadButton>())
        {
            if (ToAction(button, layout) == action) return button;
        }
        return null;
    }

    /// <summary>Aufdruck der Taste auf einem Controller dieser Bauart.</summary>
    public static string LabelFor(PadButton button, PadFamily family) => button switch
    {
        PadButton.East => family switch { PadFamily.Nintendo => "A", PadFamily.PlayStation => "○", _ => "B" },
        PadButton.South => family switch { PadFamily.Nintendo => "B", PadFamily.PlayStation => "✕", _ => "A" },
        PadButton.North => family switch { PadFamily.Nintendo => "X", PadFamily.PlayStation => "△", _ => "Y" },
        PadButton.West => family switch { PadFamily.Nintendo => "Y", PadFamily.PlayStation => "□", _ => "X" },
        PadButton.Plus => "+",
        PadButton.Minus => "−",
        PadButton.L => family == PadFamily.Nintendo ? "L" : "LB",
        PadButton.R => family == PadFamily.Nintendo ? "R" : "RB",
        PadButton.ZL => family == PadFamily.Nintendo ? "ZL" : "LT",
        PadButton.ZR => family == PadFamily.Nintendo ? "ZR" : "RT",
        PadButton.LeftStick => "L3",
        PadButton.RightStick => "R3",
        _ => "",
    };
}
