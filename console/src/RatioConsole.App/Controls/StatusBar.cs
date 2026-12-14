using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using RatioConsole.App.Theme;
using RatioConsole.Core.Input;
using RatioConsole.Core.Vpn;

namespace RatioConsole.App.Controls;

/// <summary>Obere Leiste: Wortmarke links; rechts Controller mit Akku, VPN-Zustand mit Flagge und die Uhrzeit.</summary>
public sealed class StatusBar : Grid
{
    private readonly PadChips _pads = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _vpnChip;
    private readonly TextBlock _vpnShield;
    private readonly Image _vpnFlag = new() { Width = 28, Height = 21, Margin = new Thickness(10, 0, 0, 0), Stretch = Stretch.Uniform };
    private readonly TextBlock _vpnText = Label("", "Text.Label");
    private readonly TextBlock _clock = Label("", "Text.Row");
    private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    public StatusBar()
    {
        Height = 48;
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var wordmark = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        wordmark.SetResourceReference(StyleProperty, "Text.Row");
        wordmark.Inlines.Add(new Run("Ratio ") { FontWeight = FontWeights.Light });
        wordmark.Inlines.Add(new Run("Console"));
        Children.Add(wordmark);

        _vpnShield = Icon(Icons.Shield, 22);
        var vpnContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        vpnContent.Children.Add(_vpnShield);
        vpnContent.Children.Add(_vpnFlag);
        _vpnText.Margin = new Thickness(10, 0, 0, 0);
        vpnContent.Children.Add(_vpnText);
        _vpnChip = Chip(vpnContent);

        _clock.Margin = new Thickness(28, 0, 0, 0);
        _clock.VerticalAlignment = VerticalAlignment.Center;
        Typography.SetNumeralAlignment(_clock, FontNumeralAlignment.Tabular);

        var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        right.Children.Add(_pads);
        right.Children.Add(_vpnChip);
        right.Children.Add(_clock);
        SetColumn(right, 1);
        Children.Add(right);

        _clockTimer.Tick += (_, _) => UpdateClock();
        Loaded += (_, _) => { UpdateClock(); _clockTimer.Start(); };
        Unloaded += (_, _) => _clockTimer.Stop();
    }

    /// <summary>Feste Uhrzeit für Vorschaubilder.</summary>
    public DateTime? FixedTime { get; set; }

    public void ShowPads(IReadOnlyList<PadInfo> pads) => _pads.Show(pads);

    public void ShowVpn(VpnSnapshot snapshot)
    {
        _vpnShield.SetResourceReference(TextBlock.ForegroundProperty, VpnLook.ShieldBrushKey(snapshot.State));
        _vpnFlag.Source = FlagImages.For(snapshot.Country);
        _vpnFlag.Visibility = _vpnFlag.Source is null ? Visibility.Collapsed : Visibility.Visible;
        _vpnText.Text = snapshot.State switch
        {
            VpnState.Unavailable => "Kein VPN",
            VpnState.Disabled => "VPN gesperrt",
            _ => snapshot.Country.ToUpperInvariant(),
        };
    }

    private void UpdateClock() => _clock.Text = (FixedTime ?? DateTime.Now).ToString("HH:mm");

    private static Border Chip(UIElement content)
    {
        var chip = new Border { Child = content };
        chip.SetResourceReference(StyleProperty, "Chip");
        return chip;
    }

    private static TextBlock Icon(string glyph, double size)
    {
        var icon = new TextBlock { Text = glyph, FontSize = size };
        icon.SetResourceReference(StyleProperty, "Text.Icon");
        icon.FontSize = size;
        return icon;
    }

    private static TextBlock Label(string text, string style)
    {
        var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(StyleProperty, style);
        return label;
    }
}
