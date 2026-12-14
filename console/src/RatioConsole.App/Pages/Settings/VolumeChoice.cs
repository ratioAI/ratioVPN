using System.Windows.Media;
using RatioConsole.App.Controls;
using RatioConsole.App.Services;
using RatioConsole.Core.Audio;

namespace RatioConsole.App.Pages.Settings;

/// <summary>Lautstärke als Auswahl in 5-%-Schritten wie im Overlay; A schaltet stumm und wieder laut.</summary>
internal sealed class VolumeChoice : ISettingChoice
{
    private const int MaxPercent = 100;

    private readonly IVolumeControl _volume;
    private VolumeState _state;

    public VolumeChoice(IVolumeControl volume, VolumeState state)
    {
        _volume = volume;
        _state = state;
    }

    public string ValueText => _state.IsMuted ? $"Stumm · {_state.Percent} %" : $"{_state.Percent} %";
    public ImageSource? ValueImage => null;
    public bool IsPending => false;
    public string? ConfirmText => _state.IsMuted ? "Ton an" : "Stumm";

    public bool CanStep(int direction) => direction > 0 ? _state.Percent < MaxPercent : _state.Percent > 0;

    public bool Step(int direction)
    {
        if (!CanStep(direction)) return false;
        int next = VolumeSteps.Next(_state.Percent, direction);
        _volume.SetPercent(next);
        _state = _volume.Read() ?? _state with { Percent = next };
        return true;
    }

    public bool Confirm()
    {
        _volume.SetMuted(!_state.IsMuted);
        _state = _volume.Read() ?? _state with { IsMuted = !_state.IsMuted };
        return true;
    }
}
