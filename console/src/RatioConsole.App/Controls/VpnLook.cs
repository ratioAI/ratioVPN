using RatioConsole.Core.Vpn;

namespace RatioConsole.App.Controls;

/// <summary>Farbe des VPN-Schilds je Zustand, gleich in oberer Leiste und Overlay.</summary>
public static class VpnLook
{
    public static string ShieldBrushKey(VpnState state) => state switch
    {
        VpnState.Connected => "MintBrush",
        VpnState.Connecting or VpnState.Unknown => "AmberBrush",
        _ => "CoralBrush",
    };
}
