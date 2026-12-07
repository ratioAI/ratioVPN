using System.Runtime.InteropServices;
using RatioVPN.Core.Countries;
using RatioVPN.Core.Dns;

namespace RatioVPN.Core.Windows;

/// <summary>
/// Liest die DNS-Ereignisse von Windows (Anbieter Microsoft-Windows-DNS-Client, Ereignis 3006 „Anfrage gestartet“)
/// über eine eigene Echtzeit-ETW-Sitzung. Liefert (PID, Name) an die Tipp-Vorschläge. Nichts wird gespeichert.
/// </summary>
public sealed unsafe class DnsQueryWatcher : IDnsQuerySource, IDisposable
{
    public const string SessionName = "RatioVPN-DnsWatch";
    private static readonly Guid Provider = new("1C95126E-7EEA-49A9-A3FE-A378B03DDB4D");
    private const ushort QueryStartedId = 3006;

    public event Action<int, string>? Query;

    /// <summary>Die Sitzung endete von selbst (nicht durch <see cref="Dispose"/>); Text = Grund.</summary>
    public event Action<string>? Stopped;

    private ulong _session;
    private ulong _trace = InvalidTrace;
    private Thread? _thread;
    private EventRecordCallback? _callback; // muss leben, solange ETW zurückruft
    private IntPtr _loggerName;
    private int _disposed;

    /// <summary>Sitzung starten. null = läuft, sonst der Grund (dann bleiben die Vorschläge aus).</summary>
    public string? Start()
    {
        if (!OperatingSystem.IsWindows()) return "nur unter Windows";
        try
        {
            Stop(SessionName); // liegengebliebene Sitzung (z. B. nach Absturz)
            var props = NewProperties();
            try
            {
                uint err = StartTraceW(out _session, SessionName, props);
                if (err != 0) return $"StartTrace {err}";
            }
            finally { Marshal.FreeHGlobal(props); }

            var provider = Provider;
            // Alle Schlüsselwörter: 3006 trägt Kanal-Bits; MatchAny = 0 ließe nur Ereignisse ohne Schlüsselwort durch.
            uint en = EnableTraceEx2(_session, ref provider, EVENT_CONTROL_CODE_ENABLE_PROVIDER, TRACE_LEVEL_INFORMATION,
                ulong.MaxValue, 0, 0, IntPtr.Zero);
            if (en != 0) { Stop(SessionName); return $"EnableTraceEx2 {en}"; }

            _callback = OnEvent;
            _loggerName = Marshal.StringToHGlobalUni(SessionName);
            var logfile = new EVENT_TRACE_LOGFILEW
            {
                LoggerName = _loggerName,
                ProcessTraceMode = PROCESS_TRACE_MODE_REAL_TIME | PROCESS_TRACE_MODE_EVENT_RECORD,
                EventRecordCallback = Marshal.GetFunctionPointerForDelegate(_callback),
            };
            _trace = OpenTraceW(ref logfile);
            if (_trace == InvalidTrace) { int e = Marshal.GetLastWin32Error(); Stop(SessionName); return $"OpenTrace {e}"; }

            _thread = new Thread(() =>
            {
                string reason;
                try { reason = $"ProcessTrace {ProcessTrace(new[] { _trace }, 1, IntPtr.Zero, IntPtr.Zero)}"; }
                catch (Exception ex) { reason = ex.Message; }
                if (Volatile.Read(ref _disposed) == 0) { try { Stopped?.Invoke(reason); } catch { } }
            }) { IsBackground = true, Name = "DNS-Ereignisse" };
            _thread.Start();
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    private void OnEvent(IntPtr record)
    {
        try
        {
            byte* r = (byte*)record;
            // EVENT_RECORD (x64): EventHeader.ProcessId @12, ProviderId @24, Descriptor.Id @40,
            // UserDataLength @86, UserData @96.
            if (*(Guid*)(r + 24) != Provider || *(ushort*)(r + 40) != QueryStartedId) return;
            int pid = *(int*)(r + 12);
            int len = *(ushort*)(r + 86);
            var data = *(IntPtr*)(r + 96);
            if (data == IntPtr.Zero || len == 0) return;
            var name = DnsEventPayload.ReadQueryName(new ReadOnlySpan<byte>((void*)data, len));
            if (name != null) Query?.Invoke(pid, name);
        }
        catch
        {
            // Nie eine Ausnahme in ETW zurückwerfen.
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                Stop(SessionName); // beendet ProcessTrace
                if (_trace != InvalidTrace) CloseTrace(_trace);
            }
            _thread?.Join(2000);
        }
        catch { }
        if (_loggerName != IntPtr.Zero) { Marshal.FreeHGlobal(_loggerName); _loggerName = IntPtr.Zero; }
    }

    private static void Stop(string name)
    {
        var props = NewProperties();
        try { ControlTraceW(0, name, props, EVENT_TRACE_CONTROL_STOP); }
        finally { Marshal.FreeHGlobal(props); }
    }

    /// <summary>EVENT_TRACE_PROPERTIES mit Platz für den Sitzungsnamen dahinter (ETW schreibt ihn selbst hinein).</summary>
    private static IntPtr NewProperties()
    {
        int structSize = Marshal.SizeOf<EVENT_TRACE_PROPERTIES>();
        int total = structSize + 1024 * sizeof(char);
        var p = Marshal.AllocHGlobal(total);
        new Span<byte>((void*)p, total).Clear();
        var props = new EVENT_TRACE_PROPERTIES
        {
            Wnode = new WNODE_HEADER { BufferSize = (uint)total, Flags = WNODE_FLAG_TRACED_GUID, ClientContext = 1 },
            BufferSize = 64, // KB
            MinimumBuffers = 2,
            MaximumBuffers = 8,
            LogFileMode = EVENT_TRACE_REAL_TIME_MODE,
            FlushTimer = 1,
            LoggerNameOffset = (uint)structSize,
        };
        Marshal.StructureToPtr(props, p, false);
        return p;
    }

    /// <summary>Nur für Tests: Größen der Windows-Strukturen (x64: 120 und 448 Byte).</summary>
    internal static (int Properties, int LogFile) LayoutSizes => (Marshal.SizeOf<EVENT_TRACE_PROPERTIES>(), Marshal.SizeOf<EVENT_TRACE_LOGFILEW>());

    // ---------------- P/Invoke ----------------

    private const ulong InvalidTrace = ulong.MaxValue;
    private const uint WNODE_FLAG_TRACED_GUID = 0x00020000;
    private const uint EVENT_TRACE_REAL_TIME_MODE = 0x00000100;
    private const uint EVENT_TRACE_CONTROL_STOP = 1;
    private const uint EVENT_CONTROL_CODE_ENABLE_PROVIDER = 1;
    private const byte TRACE_LEVEL_INFORMATION = 4;
    private const uint PROCESS_TRACE_MODE_REAL_TIME = 0x00000100;
    private const uint PROCESS_TRACE_MODE_EVENT_RECORD = 0x10000000;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void EventRecordCallback(IntPtr eventRecord);

    [StructLayout(LayoutKind.Sequential)]
    private struct WNODE_HEADER
    {
        public uint BufferSize;
        public uint ProviderId;
        public ulong HistoricalContext;
        public long TimeStamp;
        public Guid Guid;
        public uint ClientContext;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EVENT_TRACE_PROPERTIES
    {
        public WNODE_HEADER Wnode;
        public uint BufferSize;
        public uint MinimumBuffers;
        public uint MaximumBuffers;
        public uint MaximumFileSize;
        public uint LogFileMode;
        public uint FlushTimer;
        public uint EnableFlags;
        public int AgeLimit;
        public uint NumberOfBuffers;
        public uint FreeBuffers;
        public uint EventsLost;
        public uint BuffersWritten;
        public uint LogBuffersLost;
        public uint RealTimeBuffersLost;
        public IntPtr LoggerThreadId;
        public uint LogFileNameOffset;
        public uint LoggerNameOffset;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EVENT_TRACE_HEADER
    {
        public ushort Size;
        public ushort FieldTypeFlags;
        public uint Version;
        public uint ThreadId;
        public uint ProcessId;
        public long TimeStamp;
        public Guid Guid;
        public ulong ProcessorTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EVENT_TRACE
    {
        public EVENT_TRACE_HEADER Header;
        public uint InstanceId;
        public uint ParentInstanceId;
        public Guid ParentGuid;
        public IntPtr MofData;
        public uint MofLength;
        public uint ClientContext;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEMTIME
    {
        public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TIME_ZONE_INFORMATION
    {
        public int Bias;
        public fixed char StandardName[32];
        public SYSTEMTIME StandardDate;
        public int StandardBias;
        public fixed char DaylightName[32];
        public SYSTEMTIME DaylightDate;
        public int DaylightBias;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TRACE_LOGFILE_HEADER
    {
        public uint BufferSize;
        public uint Version;
        public uint ProviderVersion;
        public uint NumberOfProcessors;
        public long EndTime;
        public uint TimerResolution;
        public uint MaximumFileSize;
        public uint LogFileMode;
        public uint BuffersWritten;
        public Guid LogInstanceGuid;
        public IntPtr LoggerName;
        public IntPtr LogFileName;
        public TIME_ZONE_INFORMATION TimeZone;
        public long BootTime;
        public long PerfFreq;
        public long StartTime;
        public uint ReservedFlags;
        public uint BuffersLost;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EVENT_TRACE_LOGFILEW
    {
        public IntPtr LogFileName;
        public IntPtr LoggerName;
        public long CurrentTime;
        public uint BuffersRead;
        public uint ProcessTraceMode;
        public EVENT_TRACE CurrentEvent;
        public TRACE_LOGFILE_HEADER LogfileHeader;
        public IntPtr BufferCallback;
        public uint BufferSize;
        public uint Filled;
        public uint EventsLost;
        public IntPtr EventRecordCallback;
        public uint IsKernelTrace;
        public IntPtr Context;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern uint StartTraceW(out ulong sessionHandle, string sessionName, IntPtr properties);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ControlTraceW(ulong sessionHandle, string sessionName, IntPtr properties, uint controlCode);

    [DllImport("advapi32.dll")]
    private static extern uint EnableTraceEx2(ulong traceHandle, ref Guid providerId, uint controlCode, byte level,
        ulong matchAnyKeyword, ulong matchAllKeyword, uint timeout, IntPtr enableParameters);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern ulong OpenTraceW(ref EVENT_TRACE_LOGFILEW logfile);

    [DllImport("advapi32.dll")]
    private static extern uint ProcessTrace(ulong[] handleArray, uint handleCount, IntPtr startTime, IntPtr endTime);

    [DllImport("advapi32.dll")]
    private static extern uint CloseTrace(ulong traceHandle);
}
