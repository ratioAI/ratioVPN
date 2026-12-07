using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.Win32;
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

    [DllImport("iphlpapi.dll")]
    private static extern int GetBestInterface(uint destAddr, out uint bestIfIndex);

    private int _networkVersion;

    public WindowsDnsSystem()
    {
        try
        {
            NetworkChange.NetworkAddressChanged += (_, _) => Interlocked.Increment(ref _networkVersion);
            NetworkChange.NetworkAvailabilityChanged += (_, _) => Interlocked.Increment(ref _networkVersion);
        }
        catch { }
    }

    public int NetworkVersion => Volatile.Read(ref _networkVersion);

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

    /// <summary>Verbindungsspezifische Suffixe aller Adapter, primäres DNS-Suffix (Domäne) und die Suffix-Suchliste.</summary>
    public IReadOnlyCollection<string> AdapterSuffixes()
    {
        var list = new List<string>();
        try
        {
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                try { list.Add(n.GetIPProperties().DnsSuffix); } catch { }
            }
        }
        catch { }
        try { list.Add(IPGlobalProperties.GetIPGlobalProperties().DomainName); } catch { }
        list.AddRange(SearchList(@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters"));
        list.AddRange(SearchList(@"SOFTWARE\Policies\Microsoft\Windows NT\DNSClient"));
        return list.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static IEnumerable<string> SearchList(string key)
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(key);
            if (k?.GetValue("SearchList") is string v) return v.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries);
        }
        catch { }
        return Array.Empty<string>();
    }

    /// <summary>
    /// DNS-Server aller Adapter außer dem mit der Standardroute (z. B. Firmen-VPN). Adressen, die auch der Standard-Adapter
    /// nutzt (derselbe Router), zählen nicht. Unbekannte Standardroute → keine.
    /// </summary>
    public IReadOnlyCollection<IPAddress> DirectDnsServers()
    {
        try
        {
            // 8.8.8.8 steht nur für "irgendein Ziel im Internet" (Netzwerk-Byte-Reihenfolge, keine Verbindung).
            if (GetBestInterface(BitConverter.ToUInt32(new byte[] { 8, 8, 8, 8 }, 0), out uint best) != 0) return Array.Empty<IPAddress>();
            var main = new HashSet<IPAddress>();
            var others = new HashSet<IPAddress>();
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                IPInterfaceProperties props;
                try { props = n.GetIPProperties(); } catch { continue; }
                int index = -1;
                try { index = props.GetIPv4Properties()?.Index ?? -1; } catch { }
                var target = index == (int)best ? main : others;
                foreach (var a in props.DnsAddresses)
                    if (a.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6) target.Add(a.ScopeId != 0 ? new IPAddress(a.GetAddressBytes()) : a);
            }
            others.ExceptWith(main);
            return others.ToList();
        }
        catch
        {
            return Array.Empty<IPAddress>();
        }
    }
}
