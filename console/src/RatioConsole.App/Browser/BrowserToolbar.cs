using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RatioConsole.App.Controls;
using RatioConsole.App.Theme;
using RatioConsole.Core.Browser;
using RatioConsole.Core.Vpn;

namespace RatioConsole.App.Browser;

/// <summary>
/// Leiste über der Seite: zurück, vor, neu laden, Adresse als Pille, Tab-Zähler und VPN-Chip mit öffentlicher IP.
/// Die Knöpfe erreicht man mit dem Zeiger oder, in Startansicht und Sperre, mit dem Steuerkreuz.
/// </summary>
internal sealed class BrowserToolbar : Grid
{
    public const double BarHeight = 88;
    public const double ButtonSize = 72;
    public const double ItemGap = 16;
    public const double IconSize = 26;
    public const double ChipPadding = 24;
    public const double FlagWidth = 28;
    public const double FlagHeight = 21;
    public const double PlaceholderOpacity = 0.6;
    public const string AddressPlaceholder = "Suchen oder Adresse";

    private readonly Button _back;
    private readonly Button _forward;
    private readonly Button _reload;
    private readonly TextBlock _addressIcon = ButtonContent.Glyph(Icons.Search, IconSize);
    private readonly TextBlock _addressText = ButtonContent.Caption(AddressPlaceholder, "Text.Body");
    private readonly TextBlock _tabCount = ButtonContent.Caption("1", "Text.Label");
    private readonly TextBlock _vpnShield = new() { Text = Icons.Shield };
    private readonly Image _vpnFlag = new() { Width = FlagWidth, Height = FlagHeight, Stretch = Stretch.Uniform };
    private readonly TextBlock _vpnText = new() { VerticalAlignment = VerticalAlignment.Center };

    public BrowserToolbar()
    {
        Height = BarHeight;
        foreach (var width in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto })
            ColumnDefinitions.Add(new ColumnDefinition { Width = width });

        _back = IconButton(Icons.Back, () => BackRequested?.Invoke());
        _forward = IconButton(Icons.Forward, () => ForwardRequested?.Invoke());
        _reload = IconButton(Icons.Refresh, () => ReloadRequested?.Invoke());
        AddressButton = ToolbarButton(ButtonContent.Row(_addressIcon, _addressText), () => AddressRequested?.Invoke());
        var tabs = ToolbarButton(ButtonContent.Row(ButtonContent.Glyph(Icons.Tabs, IconSize), _tabCount), () => TabsRequested?.Invoke());
        Place(_back, 0);
        Place(_forward, 1);
        Place(_reload, 2);
        Place(AddressButton, 3);
        Place(tabs, 4);
        Place(BuildVpnChip(), 5);
    }

    public event Action? BackRequested;
    public event Action? ForwardRequested;
    public event Action? ReloadRequested;
    public event Action? AddressRequested;
    public event Action? TabsRequested;

    public Button AddressButton { get; }

    public void ShowTab(BrowserTab tab, bool canGoBack, bool canGoForward, int tabCount)
    {
        _back.IsEnabled = canGoBack;
        _forward.IsEnabled = canGoForward;
        _reload.IsEnabled = !tab.IsBlank;
        _tabCount.Text = tabCount.ToString();
        if (!Uri.TryCreate(tab.Url, UriKind.Absolute, out var uri))
        {
            _addressIcon.Text = Icons.Search;
            _addressText.Text = AddressPlaceholder;
            _addressText.Opacity = PlaceholderOpacity;
            return;
        }
        _addressIcon.Text = uri.Scheme == Uri.UriSchemeHttps ? Icons.Lock : Icons.Globe;
        _addressText.Text = uri.Host;
        _addressText.Opacity = 1;
    }

    /// <summary>Mint bei offenem Browser, Bernstein beim Verbinden, sonst Koralle.</summary>
    public void ShowVpn(GateState gate, string country, string? publicIp)
    {
        string brush = gate.IsOpen ? "MintBrush" : gate.Reason == BrowserGate.ReasonConnecting ? "AmberBrush" : "CoralBrush";
        _vpnShield.SetResourceReference(TextBlock.ForegroundProperty, brush);
        _vpnFlag.Source = FlagImages.For(country);
        _vpnFlag.Visibility = _vpnFlag.Source is null ? Visibility.Collapsed : Visibility.Visible;
        _vpnText.Text = gate.IsOpen ? publicIp ?? country : "Kein VPN";
    }

    private void Place(FrameworkElement element, int column)
    {
        SetColumn(element, column);
        element.Margin = new Thickness(column == 0 ? 0 : ItemGap, 0, 0, 0);
        Children.Add(element);
    }

    private Border BuildVpnChip()
    {
        _vpnShield.SetResourceReference(StyleProperty, "Text.Icon");
        _vpnShield.FontSize = IconSize;
        _vpnText.SetResourceReference(StyleProperty, "Text.Label");
        var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var part in new FrameworkElement[] { _vpnShield, _vpnFlag, _vpnText })
        {
            if (content.Children.Count > 0) part.Margin = new Thickness(ButtonContent.GlyphGap, 0, 0, 0);
            content.Children.Add(part);
        }
        var chip = new Border { Child = content, VerticalAlignment = VerticalAlignment.Center };
        chip.SetResourceReference(StyleProperty, "Chip");
        chip.Height = ButtonSize;
        chip.CornerRadius = new CornerRadius(ButtonSize / 2);
        chip.Padding = new Thickness(ChipPadding, 0, ChipPadding, 0);
        return chip;
    }

    private static Button IconButton(string glyph, Action click)
    {
        var button = ToolbarButton(ButtonContent.Glyph(glyph, IconSize), click);
        button.Width = ButtonSize;
        button.Padding = new Thickness(0);
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        return button;
    }

    private static Button ToolbarButton(object content, Action click)
    {
        var button = ButtonContent.Pill(content, click);
        button.Height = ButtonSize;
        button.VerticalAlignment = VerticalAlignment.Center;
        return button;
    }
}
