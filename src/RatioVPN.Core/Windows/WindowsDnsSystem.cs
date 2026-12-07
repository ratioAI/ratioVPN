using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using RatioVPN.Core.Dns;

namespace RatioVPN.Core.Windows;

/// <summary>Dnscache-PID, DNS-Zwischenspeicher und Adapter-Suffixe unter Windows. Fehler ergeben "unbekannt" bzw. nichts.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsDnsSystem : IDnsSystem
{
    private const uint SC_MANAGER_CONNECT = 0x0001;
    private const uint SERVICE_QUERY_STATUS = 0x0004;
    private const int SC_STATUS_PROCESS_INFO = 0;
    private const uint SERVICE_RUNNING = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct SERVICE_STATUS_PROCESS
    {
        public uint ServiceType, CurrentState, ControlsAccepted, Win32ExitCode, ServiceSpecificExitCode, CheckPoint, WaitHint, ProcessId, ServiceFlags;
    }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "OpenSCManagerW")]
    private static extern IntPtr OpenSCManager(string? machine, string? database, uint access);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "OpenServiceW")]
    private static extern IntPtr OpenService(IntPtr scm, string name, uint access);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceStatusEx(IntPtr service, int level, out SERVICE_STATUS_PROCESS status, int size, out int needed);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CloseServiceHandle(IntPtr handle);

    [DllImport("dnsapi.dll", EntryPoint = "DnsFlushResolverCache")]
    private static extern bool DnsFlushResolverCacheNative();

    public int? DnscachePid()
    {
        IntPtr scm = IntPtr.Zero, svc = IntPtr.Zero;
        try
        {
            scm = OpenSCManager(null, null, SC_MANAGER_CONNECT);
            if (scm == IntPtr.Zero) return null;
            svc = OpenService(scm, "Dnscache", SERVICE_QUERY_STATUS);
            if (svc == IntPtr.Zero) return null;
            if (!QueryServiceStatusEx(svc, SC_STATUS_PROCESS_INFO, out var st, Marshal.SizeOf<SERVICE_STATUS_PROCESS>(), out _)) return null;
            return st.CurrentState == SERVICE_RUNNING && st.ProcessId != 0 ? (int)st.ProcessId : null;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (svc != IntPtr.Zero) CloseServiceHandle(svc);
            if (scm != IntPtr.Zero) CloseServiceHandle(scm);
        }
    }

    public void FlushCache()
    {
        try { DnsFlushResolverCacheNative(); } catch { }
    }

    public IReadOnlyCollection<string> AdapterSuffixes()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Select(n => { try { return n.GetIPProperties().DnsSuffix; } catch { return ""; } })
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }
}
