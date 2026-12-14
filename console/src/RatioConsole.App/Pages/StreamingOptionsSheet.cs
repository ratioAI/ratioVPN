using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using RatioConsole.App.Browser;
using RatioConsole.App.Controls;
using RatioConsole.App.Pages.Home;
using RatioConsole.App.Services;
using RatioConsole.App.Shell;
using RatioConsole.App.Theme;
using RatioConsole.Core.Input;
using RatioConsole.Core.Streaming;

namespace RatioConsole.App.Pages;

/// <summary>Optionen einer Streaming-Kachel: „Über VPN“ als Schalter (nur für Edge) und „Ausblenden“.</summary>
public sealed class StreamingOptionsSheet : ConsoleSheet
{
    public const double SheetTop = 40;
    public const double MetaGap = 8;
    public const double SectionGap = 28;
    public const double RowWidth = 880;
    public const double RowGap = 4;
    public const double IconSize = 24;
    public const double HintBarRoom = 120;
    public const double SwitchWidth = 64;
    public const double SwitchHeight = 36;
    public const double KnobSize = 28;

    private readonly StreamingTile _tile;
    private readonly Action _changed;
    private readonly TextBlock _meta = new();
    private readonly TextBlock _info = new();
    private readonly Border _switchTrack = new();
    private readonly Ellipse _knob = new();
    private bool _useVpn;

    /// <param name="changed">Die Einstellungen der Kachel haben sich geändert; die Reihe baut sich neu.</param>
    public StreamingOptionsSheet(ConsoleContext context, StreamingTile tile, Action changed) : base(context)
    {
        _tile = tile;
        _changed = changed;
        _useVpn = tile.UseVpn;

        var title = new TextBlock { Text = tile.Title };
        title.SetResourceReference(StyleProperty, "Text.H1");
        _meta.Margin = new Thickness(0, MetaGap, 0, SectionGap);
        _meta.SetResourceReference(StyleProperty, "Text.Body");
        _meta.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");

        var rows = new StackPanel { Width = RowWidth, HorizontalAlignment = HorizontalAlignment.Left };
        if (tile.CanChooseVpn) rows.Children.Add(Row(Icons.Shield, "Über VPN", BuildSwitch(), ToggleVpn));
        rows.Children.Add(Row(Icons.Hide, "Ausblenden", null, Hide));

        BuildInfo();

        var panel = new StackPanel { Margin = new Thickness(HomePage.SideMargin, SheetTop, HomePage.SideMargin, HintBarRoom) };
        panel.Children.Add(title);
        panel.Children.Add(_meta);
        panel.Children.Add(rows);
        panel.Children.Add(_info);
        var sheet = new Border
        {
            CornerRadius = new CornerRadius(OnScreenKeyboard.SurfaceRadius, OnScreenKeyboard.SurfaceRadius, 0, 0),
            Child = panel,
        };
        sheet.SetResourceReference(Border.BackgroundProperty, "SheetBrush");
        Content = sheet;
        ShowVpnChoice();
    }

    public override IReadOnlyList<Hint> Hints { get; } =
        [new(UiAction.Confirm, "OK"), new(UiAction.Info, "Info"), new(UiAction.Back, "Zurück")];

    public override bool HandleAction(UiAction action)
    {
        if (action != UiAction.Info) return base.HandleAction(action);
        _info.Visibility = _info.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        return true;
    }

    private void ToggleVpn()
    {
        _useVpn = !_useVpn;
        StreamingCatalog.SetVpn(Context.Settings.Streaming, _tile.Id, _useVpn);
        Context.SaveSettings();
        ShowVpnChoice();
        _changed();
    }

    private void Hide()
    {
        StreamingCatalog.Hide(Context.Settings.Streaming, _tile.Id);
        Context.SaveSettings();
        Context.Navigator.CloseSheet();
        _changed();
        Context.Navigator.ShowToast($"{_tile.Title} ausgeblendet", Icons.Hide);
    }

    private void ShowVpnChoice()
    {
        _meta.Text = StreamingRowSource.Describe(_tile with { UseVpn = _useVpn });
        _knob.HorizontalAlignment = _useVpn ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        _switchTrack.SetResourceReference(Border.BackgroundProperty, _useVpn ? "AccentBrush" : "TextFaintBrush");
    }

    /// <summary>Erklärung hinter ⓘ: warum Edge meist ohne VPN startet oder warum der Browser immer darüber geht.</summary>
    private void BuildInfo()
    {
        _info.Text = _tile.CanChooseVpn
            ? "Viele Streaming-Dienste sperren VPN-Adressen. Mit VPN geht Edge über das Land der oberen Leiste, ohne VPN direkt ins Netz."
            : $"{_tile.Title} läuft im Browser der Konsole und geht deshalb immer über Ratio VPN.";
        _info.TextWrapping = TextWrapping.Wrap;
        _info.MaxWidth = RowWidth;
        _info.Margin = new Thickness(0, SectionGap, 0, 0);
        _info.Visibility = Visibility.Collapsed;
        _info.SetResourceReference(StyleProperty, "Text.Small");
    }

    /// <summary>Schalter aus Bahn und Knopf; die Zeile selbst nimmt den Fokus, deshalb reicht eine Zeichnung.</summary>
    private Border BuildSwitch()
    {
        _knob.Width = KnobSize;
        _knob.Height = KnobSize;
        _knob.Margin = new Thickness((SwitchHeight - KnobSize) / 2);
        _knob.VerticalAlignment = VerticalAlignment.Center;
        _knob.SetResourceReference(Shape.FillProperty, "TextBrush");
        _switchTrack.Width = SwitchWidth;
        _switchTrack.Height = SwitchHeight;
        _switchTrack.CornerRadius = new CornerRadius(SwitchHeight / 2);
        _switchTrack.VerticalAlignment = VerticalAlignment.Center;
        _switchTrack.Child = _knob;
        return _switchTrack;
    }

    private static Button Row(string glyph, string label, FrameworkElement? value, Action click)
    {
        var content = new DockPanel();
        var icon = ButtonContent.Glyph(glyph, IconSize);
        icon.Margin = new Thickness(0, 0, ButtonContent.GlyphGap * 2, 0);
        DockPanel.SetDock(icon, Dock.Left);
        content.Children.Add(icon);
        if (value is not null)
        {
            DockPanel.SetDock(value, Dock.Right);
            content.Children.Add(value);
        }
        content.Children.Add(ButtonContent.Caption(label, "Text.Body"));

        var row = ButtonContent.Pill(content, click, "ListButton");
        row.Margin = new Thickness(0, 0, 0, RowGap);
        return row;
    }
}
