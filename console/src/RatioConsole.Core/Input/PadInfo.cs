namespace RatioConsole.Core.Input;

/// <summary>Ein verbundener Controller für die obere Leiste.</summary>
public sealed record PadInfo(int Player, string Name, PadFamily Family, int? BatteryPercent, bool IsCharging);

/// <summary>Sticks von -1 bis 1; y wächst nach unten.</summary>
public readonly record struct StickState(double LeftX, double LeftY, double RightX, double RightY)
{
    public static readonly StickState Centered = new(0, 0, 0, 0);
}
