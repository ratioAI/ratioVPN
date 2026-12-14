using System;
using System.Runtime.InteropServices;
using RatioConsole.Core.Diagnostics;

namespace RatioConsole.App.Windows;

/// <summary>
/// Setzt das Standard-Ausgabegerät. Windows hat dafür keine öffentliche API; die Systemsteuerung „Sound“ nutzt seit
/// Windows 7 die nicht dokumentierte Schnittstelle IPolicyConfig, deshalb muss die Methodenreihenfolge unten exakt so bleiben.
/// </summary>
internal static class PolicyConfig
{
    private enum Role
    {
        Console = 0,
        Multimedia = 1,
        Communications = 2,
    }

    public static bool SetDefaultForAllRoles(string deviceId, FileLog log)
    {
        IPolicyConfig? policy = null;
        try
        {
            policy = (IPolicyConfig)new PolicyConfigClient();
            foreach (var role in new[] { Role.Console, Role.Multimedia, Role.Communications })
            {
                int result = policy.SetDefaultEndpoint(deviceId, role);
                if (result == 0) continue;
                log.Write($"Standardgerät nicht gesetzt (0x{result:X8})");
                return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            // InvalidCastException heißt: diese Windows-Version kennt die Schnittstelle nicht mehr.
            log.Write($"Standardgerät nicht gesetzt: {ex.Message}");
            return false;
        }
        finally
        {
            if (policy is not null) Marshal.ReleaseComObject(policy);
        }
    }

    [ComImport]
    [Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private class PolicyConfigClient
    {
    }

    /// <summary>Die ersten zehn Methoden braucht die Konsole nicht; sie stehen nur für die Lage von SetDefaultEndpoint in der Tabelle.</summary>
    [ComImport]
    [Guid("f8679f50-850a-41cf-9c72-430f290290c8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat(IntPtr deviceId, IntPtr format);
        [PreserveSig] int GetDeviceFormat(IntPtr deviceId, int isDefault, IntPtr format);
        [PreserveSig] int ResetDeviceFormat(IntPtr deviceId);
        [PreserveSig] int SetDeviceFormat(IntPtr deviceId, IntPtr endpointFormat, IntPtr mixFormat);
        [PreserveSig] int GetProcessingPeriod(IntPtr deviceId, int isDefault, IntPtr defaultPeriod, IntPtr minimumPeriod);
        [PreserveSig] int SetProcessingPeriod(IntPtr deviceId, IntPtr period);
        [PreserveSig] int GetShareMode(IntPtr deviceId, IntPtr mode);
        [PreserveSig] int SetShareMode(IntPtr deviceId, IntPtr mode);
        [PreserveSig] int GetPropertyValue(IntPtr deviceId, IntPtr key, IntPtr value);
        [PreserveSig] int SetPropertyValue(IntPtr deviceId, IntPtr key, IntPtr value);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, Role role);
        [PreserveSig] int SetEndpointVisibility(IntPtr deviceId, int isVisible);
    }
}
