using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RatioConsole.App.Controls;
using RatioConsole.App.Theme;
using RatioConsole.Core.Vpn;

namespace RatioConsole.App.Overlay;

/// <summary>VPN-Zeile im Overlay: Schild in der Farbe des Zustands, Flagge und die öffentliche Adresse.</summary>
internal sealed class VpnLine : StackPanel
{
    private const double ShieldSize = 24;
    /// <summary>Gleiche Größe wie die Flagge in der oberen Leiste (4:3).</summary>
    private const double FlagWidth = 28;
    private const double FlagHeight = 21;
    private const double Gap = 14;

    private readonly TextBlock _shield = OverlayParts.DimIcon(Icons.Shield, ShieldSize);
    private readonly Image _flag = new() { Width = FlagWidth, Height = FlagHeight, Margin = new Thickness(Gap, 0, 0, 0), Stretch = Stretch.Uniform };
    private readonly TextBlock _text = OverlayParts.Text("", "Text.Label");

    public VpnLine()
    {
        Orientation = Orientation.Horizontal;
        Children.Add(_shield);
        Children.Add(_flag);
        _text.Margin = new Thickness(Gap, 0, 0, 0);
        Children.Add(_text);
    }

    public void Show(VpnSnapshot snapshot)
    {
        _shield.SetResourceReference(TextBlock.ForegroundProperty, VpnLook.ShieldBrushKey(snapshot.State));
        _flag.Source = FlagImages.For(snapshot.Country);
        _flag.Visibility = _flag.Source is null ? Visibility.Collapsed : Visibility.Visible;
        _text.Text = snapshot.State switch
        {
            VpnState.Unavailable => "Kein VPN",
            VpnState.Disabled => "VPN gesperrt",
            VpnState.Connecting or VpnState.Unknown => "Verbinde …",
            VpnState.Down => "Getrennt",
            _ => snapshot.PublicIp ?? snapshot.Country.ToUpperInvariant(),
        };
    }
}
