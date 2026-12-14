using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using RatioConsole.App.Services;
using RatioConsole.Core.Diagnostics;

namespace RatioConsole.App.Windows;

/// <summary>Aktive Ausgabegeräte über die Core-Audio-API; der Standard wird über <see cref="PolicyConfig"/> gesetzt.</summary>
public sealed class AudioDevices : IAudioDevices
{
    private readonly FileLog _log;

    public AudioDevices(FileLog log) => _log = log;

    public IReadOnlyList<AudioDevice> ListOutputs()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var devices = new List<AudioDevice>();
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (device) devices.Add(new AudioDevice(device.ID, device.FriendlyName));
            }
            return devices.OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        catch (COMException ex)
        {
            _log.Write($"Ausgabegeräte nicht lesbar: {ex.Message}");
            return [];
        }
    }

    public string? DefaultOutputId()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)) return null;
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return device.ID;
        }
        catch (COMException ex)
        {
            _log.Write($"Standard-Ausgabegerät nicht lesbar: {ex.Message}");
            return null;
        }
    }

    public bool SetDefaultOutput(string id) => PolicyConfig.SetDefaultForAllRoles(id, _log);
}
