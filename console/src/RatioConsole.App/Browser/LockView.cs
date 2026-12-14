using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using RatioConsole.App.Controls;
using RatioConsole.App.Theme;

namespace RatioConsole.App.Browser;

/// <summary>
/// Sperre ohne VPN: durchgestrichenes Schild, „Kein VPN“, der Grund, „Neu verbinden“ und das Land als Chip.
/// A auf dem Land wechselt zum nächsten Land, das Ratio VPN kennt.
/// </summary>
internal sealed class LockView : StackPanel
{
    public const double ShieldSize = 160;
    public const double ShieldGlyphSize = 140;
    public const double StrikeInset = 28;
    public const double StrikeThickness = 10;
    public const double ButtonGap = 24;
    public const double FlagWidth = 36;
    public const double FlagHeight = 27;
    public const double IconSize = 24;
    public const double ChevronSize = 18;

    private readonly TextBlock _reason = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
    private readonly Image _flag = new() { Width = FlagWidth, Height = FlagHeight, Stretch = Stretch.Uniform };
    private readonly TextBlock _country = ButtonContent.Caption("", "Text.Label");

    public LockView()
    {
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        Children.Add(BuildShield());

        var title = new TextBlock { Text = "Kein VPN", HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 28, 0, 0) };
        title.SetResourceReference(StyleProperty, "Text.H1");
        Children.Add(title);
        _reason.SetResourceReference(StyleProperty, "Text.Small");
        Children.Add(_reason);

        ReconnectButton = ButtonContent.Pill(
            ButtonContent.Row(ButtonContent.Glyph(Icons.Refresh, IconSize), ButtonContent.Caption("Neu verbinden", "Text.Label")),
            () => ReconnectRequested?.Invoke());
        var countryButton = ButtonContent.Pill(
            ButtonContent.Row(_flag, _country, ButtonContent.Glyph(Icons.ChevronRight, ChevronSize)),
            () => CountryRequested?.Invoke());
        countryButton.Margin = new Thickness(ButtonGap, 0, 0, 0);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 40, 0, 0) };
        buttons.Children.Add(ReconnectButton);
        buttons.Children.Add(countryButton);
        Children.Add(buttons);
    }

    public event Action? ReconnectRequested;

    /// <summary>Nächstes Land wählen.</summary>
    public event Action? CountryRequested;

    public Button ReconnectButton { get; }

    public void Show(string reason, string country)
    {
        _reason.Text = reason;
        _country.Text = country;
        _flag.Source = FlagImages.For(country);
        _flag.Visibility = _flag.Source is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private static Grid BuildShield()
    {
        var shield = new TextBlock { Text = Icons.Shield };
        shield.SetResourceReference(StyleProperty, "Text.Icon");
        shield.FontSize = ShieldGlyphSize;
        shield.SetResourceReference(TextBlock.ForegroundProperty, "TextFaintBrush");
        var strike = new Line
        {
            X1 = StrikeInset,
            Y1 = StrikeInset,
            X2 = ShieldSize - StrikeInset,
            Y2 = ShieldSize - StrikeInset,
            StrokeThickness = StrikeThickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
        };
        strike.SetResourceReference(Shape.StrokeProperty, "CoralBrush");
        var grid = new Grid { Width = ShieldSize, Height = ShieldSize, HorizontalAlignment = HorizontalAlignment.Center };
        grid.Children.Add(shield);
        grid.Children.Add(strike);
        return grid;
    }
}
