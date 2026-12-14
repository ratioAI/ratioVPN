using System.Collections.Generic;
using System.Linq;
using RatioConsole.App.Controls;
using RatioConsole.App.Services;
using RatioConsole.App.Shell;
using RatioConsole.App.Theme;
using RatioConsole.Core.Settings;

namespace RatioConsole.App.Pages.Settings;

/// <summary>Ton: Ausgabegerät, Lautstärke, Lippensynchron-Verzögerung (über Equalizer APO) und Klänge der Oberfläche.</summary>
public sealed class SoundSection : SettingsSection
{
    public const int LipSyncMaxMs = 500;
    public const int LipSyncStepMs = 10;
    private const string LipSyncInfo =
        "Verzögert den Ton, bis er zum Bild des Beamers passt. Das übernimmt Equalizer APO; den Wert trägt setup-console.ps1 dort ein.";

    private readonly IAudioDevices _audio;
    private readonly IEqualizerApo _equalizer;
    private bool _hasShownEqualizerHint;

    public SoundSection(ConsoleContext context, IAudioDevices audio, IEqualizerApo equalizer) : base(context)
    {
        _audio = audio;
        _equalizer = equalizer;
    }

    public override string Title => "Ton";
    public override string Glyph => Icons.Speaker;

    public override IEnumerable<SettingRow> BuildRows()
    {
        yield return OutputRow();
        yield return VolumeRow();
        yield return LipSyncRow();
        yield return SettingRow.Toggle("sounds", "Klänge", () => Context.Settings.Input.UiSounds, SetUiSounds);
    }

    /// <summary>Der Hinweis zu Equalizer APO kommt einmal pro Besuch, nicht bei jedem Druck aufs Steuerkreuz.</summary>
    protected override void OnActivated() => _hasShownEqualizerHint = false;

    private SettingRow OutputRow()
    {
        var devices = _audio.ListOutputs();
        if (devices.Count == 0) return SettingRow.Info("output", "Ausgabegerät", "Keins");
        string? currentId = _audio.DefaultOutputId();
        int index = devices.Select(d => d.Id).ToList().IndexOf(currentId ?? "");
        var choice = new SettingChoice<AudioDevice>(new ChoiceList<AudioDevice>(devices, index), d => d.Name, SetOutput);
        return SettingRow.Choice("output", "Ausgabegerät", choice);
    }

    private SettingRow VolumeRow()
    {
        if (Context.Volume.Read() is not { } state) return SettingRow.Info("volume", "Lautstärke", "–");
        return SettingRow.Choice("volume", "Lautstärke", new VolumeChoice(Context.Volume, state));
    }

    private SettingRow LipSyncRow()
    {
        var values = ChoiceList.Range(0, LipSyncMaxMs, LipSyncStepMs);
        var list = ChoiceList.AtNearest(values, Context.Settings.Sound.LipSyncDelayMs);
        var choice = new SettingChoice<int>(list, ms => $"{ms} ms", SetLipSync);
        return SettingRow.Choice("lipsync", "Lippensynchron", choice).WithInfo(LipSyncInfo);
    }

    private void SetOutput(AudioDevice device)
    {
        if (_audio.SetDefaultOutput(device.Id))
        {
            Context.Settings.Sound.OutputDeviceId = device.Id;
            Context.SaveSettings();
        }
        else
        {
            ShowError("Ausgabegerät nicht umgestellt", Icons.Speaker);
        }
        // Die Lautstärke gehört zum Gerät, und bei einem Fehler soll die Zeile wieder das echte Gerät zeigen.
        RaiseRowsChanged();
    }

    private void SetLipSync(int delayMs)
    {
        Context.Settings.Sound.LipSyncDelayMs = delayMs;
        Context.SaveSettings();
        if (_equalizer.TrySetDelay(delayMs) || _hasShownEqualizerHint) return;
        _hasShownEqualizerHint = true;
        // Meist darf das Konto die Datei nicht ändern; gespeichert ist der Wert trotzdem, das Setup übernimmt ihn.
        Context.Navigator.ShowToast("Wirkt nach setup-console.ps1", Icons.Info, ToastKind.Info);
    }

    private void SetUiSounds(bool isOn)
    {
        Context.Settings.Input.UiSounds = isOn;
        Context.Sounds.Enabled = isOn && !Context.ReduceMotion;
        Context.SaveSettings();
    }
}
