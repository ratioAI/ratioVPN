using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using RatioConsole.App.Controls;
using RatioConsole.App.Overlay;
using RatioConsole.App.Services;
using RatioConsole.App.Theme;
using RatioConsole.Core.Input;
using RatioConsole.Core.Settings;

namespace RatioConsole.App.Pages.Settings;

/// <summary>Controller: Tastenbelegung, Joy-Cons zusammen oder getrennt, verbundene Controller und Bluetooth-Kopplung.</summary>
public sealed class ControllerSection : SettingsSection
{
    private const double BatteryIconSize = 22;
    private const double BatteryTextGap = 8;
    private const string LayoutInfo = "Bestätigen mit der unteren statt der rechten Taste, wie bei Xbox-Controllern.";
    private const string JoyConInfo = "Zusammen: zwei Joy-Cons sind ein Controller. Getrennt: jeder Joy-Con ist ein eigener Spieler.";
    private const string PairInfo = "Am Controller die Kopplungstaste drücken, bis die Lichter laufen; dann hier suchen.";

    private static readonly JoyConMode[] JoyConModes = [JoyConMode.Combined, JoyConMode.Separate];

    private readonly IBluetoothPairing _bluetooth;

    public ControllerSection(ConsoleContext context, IBluetoothPairing bluetooth) : base(context) => _bluetooth = bluetooth;

    public override string Title => "Controller";
    public override string Glyph => Icons.Gamepad;

    public override IEnumerable<SettingRow> BuildRows()
    {
        var input = Context.Settings.Input;
        yield return SettingRow.Toggle("layout", "A/B tauschen", () => input.Layout == ButtonLayout.Xbox, SetSwappedLayout).WithInfo(LayoutInfo);
        var joyCons = new ChoiceList<JoyConMode>(JoyConModes, input.JoyCons == JoyConMode.Separate ? 1 : 0);
        yield return SettingRow.Choice("joycons", "Joy-Cons", new SettingChoice<JoyConMode>(joyCons, JoyConText, SetJoyCons)).WithInfo(JoyConInfo);
        foreach (var row in PadRows()) yield return row;
        yield return SettingRow.Action("pair", "Neuen Controller koppeln", null, "Koppeln", ShowPairing).WithInfo(PairInfo);
    }

    protected override void OnActivated() => Context.Pads.PadsChanged += RaiseRowsChanged;

    protected override void OnDeactivated() => Context.Pads.PadsChanged -= RaiseRowsChanged;

    private IEnumerable<SettingRow> PadRows()
    {
        var pads = Context.Pads.Pads;
        if (pads.Count == 0)
        {
            yield return SettingRow.Info("pads", "Controller", "Keiner verbunden");
            yield break;
        }
        foreach (var pad in pads)
        {
            var row = SettingRow.Info($"pad:{pad.Player}", pad.Name, $"Spieler {pad.Player}");
            if (pad.BatteryPercent is { } percent) row.WithAdornment(BatteryLabel(percent, pad.IsCharging));
            yield return row;
        }
    }

    private static StackPanel BatteryLabel(int percent, bool isCharging)
    {
        var icon = OverlayParts.DimIcon(Icons.Battery(percent, isCharging), BatteryIconSize);
        if (percent < PadChips.LowBatteryPercent && !isCharging) icon.SetResourceReference(TextBlock.ForegroundProperty, "AmberBrush");
        var text = new TextBlock { Text = $"{percent} %", Margin = new Thickness(BatteryTextGap, 0, 0, 0) };
        text.SetResourceReference(FrameworkElement.StyleProperty, "Text.Body");
        text.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        var label = new StackPanel { Orientation = Orientation.Horizontal };
        label.Children.Add(icon);
        label.Children.Add(text);
        return label;
    }

    private static string JoyConText(JoyConMode mode) => mode == JoyConMode.Separate ? "Getrennt" : "Zusammen";

    private void SetSwappedLayout(bool isSwapped)
    {
        Context.Settings.Input.Layout = isSwapped ? ButtonLayout.Xbox : ButtonLayout.Nintendo;
        Context.SaveSettings();
        Context.Navigator.RefreshHints();
    }

    private void SetJoyCons(JoyConMode mode)
    {
        Context.Settings.Input.JoyCons = mode;
        Context.SaveSettings();
        Context.RestartControllers();
    }

    private void ShowPairing() => Context.Navigator.ShowSheet(new BluetoothPairingSheet(Context, _bluetooth));
}
