using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using RatioConsole.App.Services;
using RatioConsole.Core.Diagnostics;
using RatioConsole.Core.Display;

namespace RatioConsole.App.Windows;

/// <summary>
/// Modi des Hauptanzeigegeräts über EnumDisplaySettingsEx und ChangeDisplaySettingsEx. Zur Probe wird nur umgeschaltet;
/// erst „Behalten“ schreibt den Modus ins Benutzerprofil.
/// </summary>
public sealed class DisplayModes : IDisplayModes
{
    /// <summary>Kleinere Modi sind am Beamer aus drei Metern nicht lesbar und machen die Auswahl nur lang.</summary>
    private const int MinWidth = 1280;
    private const int MinHeight = 720;
    private const int TrueColorBits = 32;
    /// <summary>0 und 1 Hz bedeuten „Standard der Hardware“ und sind keine echte Bildrate.</summary>
    private const int MinRealRate = 2;

    private const int EnumCurrentSettings = -1;
    private const int DisplayDevicePrimary = 0x4;
    private const int DisplayInterlaced = 0x2;
    private const int FieldsPelsWidth = 0x80000;
    private const int FieldsPelsHeight = 0x100000;
    private const int FieldsDisplayFrequency = 0x400000;
    private const int UpdateRegistry = 0x1;
    private const int ChangeSuccessful = 0;
    private const int DeviceNameLength = 32;
    private const int DeviceTextLength = 128;

    private readonly FileLog _log;

    public DisplayModes(FileLog log) => _log = log;

    public IReadOnlyList<DisplayMode> List()
    {
        var device = PrimaryDeviceName();
        var modes = new List<DisplayMode>();
        var devMode = NewDevMode();
        for (int index = 0; EnumDisplaySettingsEx(device, index, ref devMode, 0); index++)
        {
            if (IsUsable(devMode)) modes.Add(ToMode(devMode));
        }
        return modes;
    }

    public DisplayMode? Current()
    {
        var devMode = NewDevMode();
        return EnumDisplaySettingsEx(PrimaryDeviceName(), EnumCurrentSettings, ref devMode, 0) ? ToMode(devMode) : null;
    }

    public bool ApplyTemporarily(DisplayMode mode) => Change(mode, 0, "Probe");

    public bool Keep(DisplayMode mode) => Change(mode, UpdateRegistry, "Speichern");

    public void Revert()
    {
        // Ohne Modus kehrt Windows zum gespeicherten Modus zurück.
        int result = ChangeDisplaySettingsEx(PrimaryDeviceName(), IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);
        if (result != ChangeSuccessful) _log.Write($"Anzeige nicht zurückgesetzt (Code {result})");
    }

    private bool Change(DisplayMode mode, int flags, string purpose)
    {
        var devMode = NewDevMode();
        devMode.PelsWidth = mode.Width;
        devMode.PelsHeight = mode.Height;
        devMode.DisplayFrequency = mode.RefreshRate;
        devMode.Fields = FieldsPelsWidth | FieldsPelsHeight | FieldsDisplayFrequency;
        int result = ChangeDisplaySettingsEx(PrimaryDeviceName(), ref devMode, IntPtr.Zero, flags, IntPtr.Zero);
        if (result == ChangeSuccessful) return true;
        _log.Write($"Anzeige {mode.Width}x{mode.Height} {mode.RefreshRate} Hz ({purpose}) abgelehnt (Code {result})");
        return false;
    }

    private static bool IsUsable(DevMode devMode) =>
        devMode.BitsPerPel == TrueColorBits
        && (devMode.DisplayFlags & DisplayInterlaced) == 0
        && devMode.PelsWidth >= MinWidth
        && devMode.PelsHeight >= MinHeight
        && devMode.DisplayFrequency >= MinRealRate;

    private static DisplayMode ToMode(DevMode devMode) => new(devMode.PelsWidth, devMode.PelsHeight, devMode.DisplayFrequency);

    private static DevMode NewDevMode() => new() { Size = (short)Marshal.SizeOf<DevMode>() };

    /// <summary>Name des Hauptbildschirms (z. B. \\.\DISPLAY1); null überlässt Windows die Wahl.</summary>
    private static string? PrimaryDeviceName()
    {
        var device = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
        for (int index = 0; EnumDisplayDevices(null, index, ref device, 0); index++)
        {
            if ((device.StateFlags & DisplayDevicePrimary) != 0) return device.DeviceName;
            device.Size = Marshal.SizeOf<DisplayDevice>();
        }
        return null;
    }

    /// <summary>DEVMODEW, nur mit den Feldern für Anzeigegeräte benannt; die Größe muss 220 Bytes ergeben.</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = DeviceNameLength)] public string DeviceName;
        public short SpecVersion;
        public short DriverVersion;
        public short Size;
        public short DriverExtra;
        public int Fields;
        public int PositionX;
        public int PositionY;
        public int DisplayOrientation;
        public int DisplayFixedOutput;
        public short Color;
        public short Duplex;
        public short YResolution;
        public short TrueTypeOption;
        public short Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = DeviceNameLength)] public string FormName;
        public short LogPixels;
        public int BitsPerPel;
        public int PelsWidth;
        public int PelsHeight;
        public int DisplayFlags;
        public int DisplayFrequency;
        public int IcmMethod;
        public int IcmIntent;
        public int MediaType;
        public int DitherType;
        public int Reserved1;
        public int Reserved2;
        public int PanningWidth;
        public int PanningHeight;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = DeviceNameLength)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = DeviceTextLength)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = DeviceTextLength)] public string DeviceId;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = DeviceTextLength)] public string DeviceKey;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string? device, int index, ref DisplayDevice displayDevice, int flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettingsEx(string? deviceName, int modeIndex, ref DevMode devMode, int flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsEx(string? deviceName, ref DevMode devMode, IntPtr window, int flags, IntPtr parameter);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsEx(string? deviceName, IntPtr devMode, IntPtr window, int flags, IntPtr parameter);
}
