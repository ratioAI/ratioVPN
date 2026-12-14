using System.Collections.Generic;
using RatioConsole.App.Controls;
using RatioConsole.App.Services;
using RatioConsole.App.Shell;
using RatioConsole.App.Theme;
using RatioConsole.Core.Display;
using RatioConsole.Core.Settings;

namespace RatioConsole.App.Pages.Settings;

/// <summary>
/// Bild: Auflösung und Bildrate des Hauptbildschirms. Links/rechts merkt einen Modus nur vor, A schaltet zur Probe um;
/// ohne „Behalten“ innerhalb von 15 Sekunden kommt der alte Modus zurück, falls der Beamer nichts mehr zeigt.
/// </summary>
public sealed class DisplaySection : SettingsSection
{
    private readonly IDisplayModes _display;

    public DisplaySection(ConsoleContext context, IDisplayModes display) : base(context) => _display = display;

    public override string Title => "Bild";
    public override string Glyph => Icons.Display;

    public override IEnumerable<SettingRow> BuildRows()
    {
        var modes = _display.List();
        if (_display.Current() is not { } current || modes.Count == 0)
        {
            yield return SettingRow.Info("display", "Anzeige", "Nicht lesbar");
            yield break;
        }
        yield return ResolutionRow(modes, current);
        yield return RateRow(modes, current);
    }

    private SettingRow ResolutionRow(IReadOnlyList<DisplayMode> modes, DisplayMode current)
    {
        var list = ChoiceList.AtNearest(DisplayModeList.Resolutions(modes), current.Size, s => (double)s.Width * s.Height);
        var choice = new SettingChoice<DisplaySize>(list, s => s.ToString(), size =>
        {
            if (DisplayModeList.WithResolution(modes, size, current.RefreshRate) is { } mode) ApplyWithConfirmation(mode);
        }, isDeferred: true);
        return SettingRow.Choice("resolution", "Auflösung", choice);
    }

    private SettingRow RateRow(IReadOnlyList<DisplayMode> modes, DisplayMode current)
    {
        var rates = DisplayModeList.RefreshRates(modes, current.Size);
        if (rates.Count == 0) rates = [current.RefreshRate];
        var list = ChoiceList.AtNearest(rates, current.RefreshRate);
        var choice = new SettingChoice<int>(list, rate => $"{rate} Hz",
            rate => ApplyWithConfirmation(current with { RefreshRate = rate }), isDeferred: true);
        return SettingRow.Choice("rate", "Bildrate", choice);
    }

    private void ApplyWithConfirmation(DisplayMode mode)
    {
        if (!_display.ApplyTemporarily(mode))
        {
            ShowError("Modus wird nicht unterstützt", Icons.Display);
            RaiseRowsChanged();
            return;
        }
        Context.Navigator.ShowSheet(new DisplayKeepSheet(Context, keep: () => Keep(mode), revert: Revert));
    }

    private void Keep(DisplayMode mode)
    {
        if (!_display.Keep(mode)) Context.Navigator.ShowToast("Gilt nur bis zum Neustart", Icons.Display, ToastKind.Warning);
        var settings = Context.Settings.Display;
        settings.Width = mode.Width;
        settings.Height = mode.Height;
        settings.RefreshRate = mode.RefreshRate;
        Context.SaveSettings();
        RaiseRowsChanged();
    }

    private void Revert()
    {
        _display.Revert();
        RaiseRowsChanged();
    }
}
