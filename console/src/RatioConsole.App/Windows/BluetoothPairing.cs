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

    /// <summary>
    /// Klassisches Bluetooth (Switch-Controller, DualSense) und Bluetooth LE (Xbox-Controller seit 2021) haben getrennte
    /// Gerätelisten; beide werden zugleich durchsucht, und eine gescheiterte Suche verdeckt die andere nicht.
    /// </summary>
    public async Task<IReadOnlyList<BluetoothCandidate>> FindUnpairedAsync()
    {
        var lists = await Task.WhenAll(
            FindAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(false), "Bluetooth"),
            FindAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(false), "Bluetooth LE"));
        return lists
            .SelectMany(devices => devices)
            .Where(d => !string.IsNullOrWhiteSpace(d.Name))
            .DistinctBy(d => d.Id)
            .Select(d => new BluetoothCandidate(d.Id, d.Name.Trim()))
            .OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public async Task<bool> PairAsync(BluetoothCandidate device)
    {
        try
        {
            // Beide Suchen liefern Kopplungsendpunkte; ihre ID gilt nur zusammen mit dieser Art.
            var info = await DeviceInformation.CreateFromIdAsync(device.Id, [], DeviceInformationKind.AssociationEndpoint);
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

    private async Task<IReadOnlyList<DeviceInformation>> FindAsync(string selector, string protocolName)
    {
        try
        {
            return await DeviceInformation.FindAllAsync(selector);
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException)
        {
            _log.Write($"{protocolName}-Suche fehlgeschlagen: {ex.Message}");
            return [];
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
