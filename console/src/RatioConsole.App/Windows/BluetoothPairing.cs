using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using RatioConsole.App.Services;
using RatioConsole.Core.Diagnostics;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace RatioConsole.App.Windows;

/// <summary>
/// Bluetooth-Geräte in Kopplungsbereitschaft über die Windows-Geräteliste. Gekoppelt wird mit eigener Bestätigung statt
/// über den Windows-Dialog, weil es im Konto „Konsole“ keine Taskleiste gibt, in der dieser Dialog erscheinen könnte.
/// </summary>
public sealed class BluetoothPairing : IBluetoothPairing
{
    private readonly FileLog _log;

    public BluetoothPairing(FileLog log) => _log = log;

    public async Task<IReadOnlyList<BluetoothCandidate>> FindUnpairedAsync()
    {
        try
        {
            var selector = BluetoothDevice.GetDeviceSelectorFromPairingState(false);
            var devices = await DeviceInformation.FindAllAsync(selector);
            return devices
                .Where(d => !string.IsNullOrWhiteSpace(d.Name))
                .Select(d => new BluetoothCandidate(d.Id, d.Name.Trim()))
                .OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException)
        {
            _log.Write($"Bluetooth-Suche fehlgeschlagen: {ex.Message}");
            return [];
        }
    }

    public async Task<bool> PairAsync(BluetoothCandidate device)
    {
        try
        {
            var info = await DeviceInformation.CreateFromIdAsync(device.Id);
            var status = await PairConfirmOnlyAsync(info);
            // Geräte ohne einfache Bestätigung (PIN) bekommen die normale Kopplung von Windows.
            if (status == DevicePairingResultStatus.RequiredHandlerNotRegistered) status = (await info.Pairing.PairAsync()).Status;
            if (status is DevicePairingResultStatus.Paired or DevicePairingResultStatus.AlreadyPaired) return true;
            _log.Write($"Bluetooth: {device.Name} nicht gekoppelt ({status})");
            return false;
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or ArgumentException)
        {
            _log.Write($"Bluetooth: {device.Name} nicht gekoppelt: {ex.Message}");
            return false;
        }
    }

    private static async Task<DevicePairingResultStatus> PairConfirmOnlyAsync(DeviceInformation info)
    {
        var custom = info.Pairing.Custom;
        custom.PairingRequested += AcceptConfirmation;
        try
        {
            return (await custom.PairAsync(DevicePairingKinds.ConfirmOnly)).Status;
        }
        finally
        {
            custom.PairingRequested -= AcceptConfirmation;
        }
    }

    /// <summary>Controller haben keine Anzeige; „nur bestätigen“ ist die einzige Art, die hier angefragt wird.</summary>
    private static void AcceptConfirmation(DeviceInformationCustomPairing sender, DevicePairingRequestedEventArgs args)
    {
        if (args.PairingKind == DevicePairingKinds.ConfirmOnly) args.Accept();
    }
}
