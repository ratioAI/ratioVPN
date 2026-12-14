using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using RatioConsole.Core.Display;

namespace RatioConsole.App.Services.Demo;

/// <summary>Erfundene Geräte für die Einstellungen; nichts davon berührt Ton, Anzeige, Bluetooth oder WLAN.</summary>
public static class DemoSettingsServices
{
    public static SettingsServices Create() =>
        new(new DemoAudioDevices(), new DemoEqualizerApo(), new DemoDisplayModes(), new DemoBluetoothPairing(), new DemoWifiNetworks());
}

public sealed class DemoAudioDevices : IAudioDevices
{
    private readonly List<AudioDevice> _devices =
    [
        new("demo-hdmi", "Beamer (HDMI)"),
        new("demo-headset", "Kopfhörer"),
        new("demo-speaker", "Lautsprecher"),
    ];

    private string _defaultId = "demo-hdmi";

    public IReadOnlyList<AudioDevice> ListOutputs() => _devices;

    public string? DefaultOutputId() => _defaultId;

    public bool SetDefaultOutput(string id)
    {
        if (_devices.All(d => d.Id != id)) return false;
        _defaultId = id;
        return true;
    }
}

public sealed class DemoEqualizerApo : IEqualizerApo
{
    public bool TrySetDelay(int delayMs) => true;
}

public sealed class DemoDisplayModes : IDisplayModes
{
    private static readonly DisplayMode Standard = new(1920, 1080, 60);

    private readonly List<DisplayMode> _modes =
    [
        new(1280, 720, 60),
        new(1920, 1080, 50),
        Standard,
        new(1920, 1080, 120),
        new(2560, 1440, 60),
        new(3840, 2160, 30),
        new(3840, 2160, 60),
    ];

    private DisplayMode _saved = Standard;
    private DisplayMode _current = Standard;

    public IReadOnlyList<DisplayMode> List() => _modes;

    public DisplayMode? Current() => _current;

    public bool ApplyTemporarily(DisplayMode mode)
    {
        _current = mode;
        return true;
    }

    public bool Keep(DisplayMode mode)
    {
        _saved = mode;
        return true;
    }

    public void Revert() => _current = _saved;
}

public sealed class DemoBluetoothPairing : IBluetoothPairing
{
    public Task<IReadOnlyList<BluetoothCandidate>> FindUnpairedAsync() =>
        Task.FromResult<IReadOnlyList<BluetoothCandidate>>(
        [
            new("demo-bt-pro", "Pro Controller"),
            new("demo-bt-left", "Joy-Con (L)"),
            new("demo-bt-right", "Joy-Con (R)"),
        ]);

    public Task<bool> PairAsync(BluetoothCandidate device) => Task.FromResult(true);
}

public sealed class DemoWifiNetworks : IWifiNetworks
{
    private string _connected = "Heimnetz";

    public Task<WifiScan> ScanAsync()
    {
        (string Ssid, int Bars, bool IsSecured)[] networks =
        [
            ("Heimnetz", 4, true),
            ("Heimnetz-5G", 3, true),
            ("Café am Eck", 2, false),
            ("Nachbarn", 1, true),
        ];
        var list = networks
            .Select(n => new WifiNetwork(n.Ssid, n.Bars, n.IsSecured, n.Ssid == _connected))
            .ToList();
        return Task.FromResult(new WifiScan(WifiAccess.Allowed, list));
    }

    public Task<bool> ConnectAsync(WifiNetwork network, string? password)
    {
        _connected = network.Ssid;
        return Task.FromResult(true);
    }
}
