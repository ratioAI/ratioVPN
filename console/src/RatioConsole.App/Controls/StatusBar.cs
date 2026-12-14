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
    public const int LowBatteryPercent = 20;

    private readonly StackPanel _pads = new() { Orientation = Orientation.Horizontal };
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

    public void ShowPads(IReadOnlyList<PadInfo> pads)
    {
        _pads.Children.Clear();
        foreach (var pad in pads)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            content.Children.Add(Icon(Icons.Gamepad, 22));
            var number = Label(pad.Player.ToString(), "Text.Label");
            number.Margin = new Thickness(8, 0, 0, 0);
            content.Children.Add(number);
            if (pad.BatteryPercent is { } percent)
            {
                var battery = Icon(Icons.Battery(percent, pad.IsCharging), 20);
                battery.Margin = new Thickness(10, 0, 0, 0);
                battery.SetResourceReference(TextBlock.ForegroundProperty, percent < LowBatteryPercent && !pad.IsCharging ? "AmberBrush" : "TextDimBrush");
                content.Children.Add(battery);
            }
            var chip = Chip(content);
            chip.Margin = new Thickness(0, 0, 12, 0);
            _pads.Children.Add(chip);
        }
    }

    public void ShowVpn(VpnSnapshot snapshot)
    {
        string brush = snapshot.State switch
        {
            VpnState.Connected => "MintBrush",
            VpnState.Connecting or VpnState.Unknown => "AmberBrush",
            _ => "CoralBrush",
        };
        _vpnShield.SetResourceReference(TextBlock.ForegroundProperty, brush);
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
