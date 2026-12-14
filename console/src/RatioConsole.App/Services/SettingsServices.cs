namespace RatioConsole.App.Services;

/// <summary>Geräte und Systemzugriffe, die nur die Einstellungen brauchen; mit „--demo“ und in der Vorschau erfundene.</summary>
public sealed record SettingsServices(
    IAudioDevices Audio,
    IEqualizerApo EqualizerApo,
    IDisplayModes Display,
    IBluetoothPairing Bluetooth,
    IWifiNetworks Wifi);
