using System;
using System.Runtime.InteropServices;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using RatioConsole.App.Services;
using RatioConsole.Core.Diagnostics;

namespace RatioConsole.App.Windows;

/// <summary>
/// Lautstärke des Standard-Ausgabegeräts über die Core-Audio-API. Das Gerät wird neu geholt, sobald Windows das
/// Standardgerät wechselt (Beamer an/aus, Kopfhörer) oder ein Aufruf mit einem COM-Fehler scheitert.
/// Nur vom UI-Thread benutzen.
/// </summary>
public sealed class SystemVolume : IVolumeControl
{
    private const int Attempts = 2;
    private const int FullPercent = 100;

    private readonly FileLog _log;
    private readonly DefaultDeviceWatcher _watcher = new();
    private MMDeviceEnumerator? _enumerator;
    private MMDevice? _device;

    public SystemVolume(FileLog log) => _log = log;

    public VolumeState? Read() =>
        Use(volume => new VolumeState((int)Math.Round(volume.MasterVolumeLevelScalar * FullPercent), volume.Mute));

    public void SetPercent(int percent) => Use(volume =>
    {
        volume.MasterVolumeLevelScalar = Math.Clamp(percent, 0, FullPercent) / (float)FullPercent;
        return true;
    });

    public void SetMuted(bool muted) => Use(volume =>
    {
        volume.Mute = muted;
        return true;
    });

    private T? Use<T>(Func<AudioEndpointVolume, T> call) where T : struct
    {
        for (int attempt = 1; attempt <= Attempts; attempt++)
        {
            try
            {
                var device = CurrentDevice();
                return device is null ? null : call(device.AudioEndpointVolume);
            }
            catch (COMException ex)
            {
                // Typisch nach dem Abziehen des Geräts: Verweis verwerfen und einmal mit dem neuen Standard versuchen.
                ReleaseDevice();
                if (attempt == Attempts) _log.Write($"Lautstärke nicht erreichbar: {ex.Message}");
            }
        }
        return null;
    }

    private MMDevice? CurrentDevice()
    {
        if (_watcher.TakeChange()) ReleaseDevice();
        if (_device is not null) return _device;
        _enumerator ??= CreateEnumerator();
        if (!_enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)) return null;
        _device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        return _device;
    }

    private MMDeviceEnumerator CreateEnumerator()
    {
        var enumerator = new MMDeviceEnumerator();
        int result = enumerator.RegisterEndpointNotificationCallback(_watcher);
        // Ohne Meldungen bemerkt die Konsole einen Gerätewechsel erst am nächsten COM-Fehler.
        if (result != 0) _log.Write($"Gerätewechsel werden nicht gemeldet (0x{result:X8})");
        return enumerator;
    }

    private void ReleaseDevice()
    {
        _device?.Dispose();
        _device = null;
    }

    /// <summary>Merkt sich einen Wechsel des Standardgeräts; Windows meldet ihn aus einem fremden Thread.</summary>
    private sealed class DefaultDeviceWatcher : IMMNotificationClient
    {
        private int _changed;

        public bool TakeChange() => Interlocked.Exchange(ref _changed, 0) == 1;

        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
        {
            if (flow == DataFlow.Render) Interlocked.Exchange(ref _changed, 1);
        }

        public void OnDeviceStateChanged(string deviceId, DeviceState newState) => Interlocked.Exchange(ref _changed, 1);

        public void OnDeviceAdded(string pwstrDeviceId)
        {
            // Ein neues Gerät ändert den Standard nicht; meldet Windows ihn um, kommt OnDefaultDeviceChanged.
        }

        public void OnDeviceRemoved(string deviceId) => Interlocked.Exchange(ref _changed, 1);

        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key)
        {
            // Namen und Formate sind für die Lautstärke egal.
        }
    }
}
