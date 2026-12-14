using System;

namespace RatioConsole.App.Services.Demo;

/// <summary>Lautstärke nur im Speicher, damit Vorschau und „--demo“ das echte Gerät nicht verstellen.</summary>
public sealed class DemoVolume : IVolumeControl
{
    private const int StartPercent = 60;

    private VolumeState _state = new(StartPercent, false);

    public VolumeState? Read() => _state;

    public void SetPercent(int percent) => _state = _state with { Percent = Math.Clamp(percent, 0, 100) };

    public void SetMuted(bool muted) => _state = _state with { IsMuted = muted };
}
