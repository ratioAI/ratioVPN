namespace RatioConsole.App.Services;

/// <summary>Lautstärke in Prozent (0–100) und Stummschaltung des Ausgabegeräts.</summary>
public readonly record struct VolumeState(int Percent, bool IsMuted);

/// <summary>Lautstärke des Windows-Standard-Ausgabegeräts für Overlay und Einstellungen.</summary>
public interface IVolumeControl
{
    /// <returns>null, wenn kein Ausgabegerät erreichbar ist.</returns>
    VolumeState? Read();

    void SetPercent(int percent);

    void SetMuted(bool muted);
}
