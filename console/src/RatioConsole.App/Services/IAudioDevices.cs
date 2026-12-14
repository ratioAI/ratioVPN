using System.Collections.Generic;

namespace RatioConsole.App.Services;

public sealed record AudioDevice(string Id, string Name);

/// <summary>Aktive Ausgabegeräte und das Windows-Standardgerät für Einstellungen → Ton.</summary>
public interface IAudioDevices
{
    /// <summary>Leer, wenn kein Gerät aktiv oder die Liste nicht lesbar ist.</summary>
    IReadOnlyList<AudioDevice> ListOutputs();

    string? DefaultOutputId();

    /// <summary>Macht das Gerät für alle Rollen (Spiele, Medien, Sprache) zum Standard.</summary>
    bool SetDefaultOutput(string id);
}

/// <summary>Lippensynchron-Verzögerung über Equalizer APO.</summary>
public interface IEqualizerApo
{
    /// <returns>false, wenn Equalizer APO nicht installiert ist oder das Konto die eingebundene Datei nicht ändern darf.</returns>
    bool TrySetDelay(int delayMs);
}
