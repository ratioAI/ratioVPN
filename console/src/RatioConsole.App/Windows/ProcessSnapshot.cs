using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using RatioConsole.Core.Library;

namespace RatioConsole.App.Windows;

/// <summary>
/// Laufende Prozesse der eigenen Windows-Sitzung mit Programmpfad und Startzeit. Ein Spiel, das nach einer Adminabfrage
/// unter dem Adminkonto läuft, lässt sich vom Standardkonto nicht öffnen; seinen Pfad verrät Windows trotzdem, nur die
/// Startzeit nicht. Dienste aus Sitzung 0 fehlen, damit sie nie als Spiel zählen.
/// </summary>
public static class ProcessSnapshot
{
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const int SystemProcessIdInformation = 88;
    private const int StatusSuccess = 0;
    /// <summary>Längster Pfad, den Windows mit dem Präfix \\?\ erlaubt; passt in die 16-Bit-Länge eines UNICODE_STRING.</summary>
    private const int MaxPathChars = 32767;
    /// <summary>Gerätenamen wie \Device\HarddiskVolume12 sind kurz; mehr Platz braucht QueryDosDevice nicht.</summary>
    private const int MaxDeviceNameChars = 1024;
    private const string ConsentProcessName = "consent";

    /// <summary>Sitzung der Konsole; ein Spiel läuft immer in derselben, auch nach einer Adminabfrage.</summary>
    private static readonly int OwnSessionId = ReadOwnSessionId();

    public static IReadOnlyList<ProcessInfo> Take()
    {
        var processes = new List<ProcessInfo>();
        var pathBuffer = new char[MaxPathChars];
        IReadOnlyDictionary<string, string>? drivesByDevice = null;
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                if (process.SessionId != OwnSessionId) continue;
                if (ReadProcess(process.Id, pathBuffer) is { } info)
                {
                    processes.Add(info);
                    continue;
                }
                drivesByDevice ??= DrivesByDevice();
                processes.Add(new ProcessInfo(process.Id, ReadPathWithoutHandle(process.Id, pathBuffer, drivesByDevice), null));
            }
        }
        return processes;
    }

    /// <summary>Fragt Windows gerade nach Adminrechten? consent.exe läuft als SYSTEM, sein Name ist trotzdem sichtbar.</summary>
    public static bool IsConsentPromptOpen()
    {
        var prompts = Process.GetProcessesByName(ConsentProcessName);
        foreach (var prompt in prompts) prompt.Dispose();
        return prompts.Length > 0;
    }

    private static int ReadOwnSessionId()
    {
        using var current = Process.GetCurrentProcess();
        return current.SessionId;
    }

    private static ProcessInfo? ReadProcess(int id, char[] pathBuffer)
    {
        using var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, id);
        if (handle.IsInvalid) return null;
        int length = pathBuffer.Length;
        if (!QueryFullProcessImageName(handle, 0, pathBuffer, ref length)) return null;
        DateTimeOffset? started = GetProcessTimes(handle, out long creation, out _, out _, out _)
            ? DateTimeOffset.FromFileTime(creation)
            : null;
        return new ProcessInfo(id, new string(pathBuffer, 0, length), started);
    }

    /// <summary>Pfad über die Prozess-ID statt über ein Handle; Windows liefert ihn als Kernel-Pfad (\Device\…).</summary>
    private static unsafe string? ReadPathWithoutHandle(int id, char[] pathBuffer, IReadOnlyDictionary<string, string> drivesByDevice)
    {
        fixed (char* buffer = pathBuffer)
        {
            var info = new ProcessIdInformation
            {
                ProcessId = id,
                MaximumLength = (ushort)(pathBuffer.Length * sizeof(char)),
                Buffer = (IntPtr)buffer,
            };
            int status = NtQuerySystemInformation(SystemProcessIdInformation, ref info, Marshal.SizeOf<ProcessIdInformation>(), out _);
            if (status != StatusSuccess || info.Length == 0) return null;
            return WindowsPath.FromDevicePath(new string(buffer, 0, info.Length / sizeof(char)), drivesByDevice);
        }
    }

    /// <summary>Gerät → Laufwerk für alle Laufwerksbuchstaben, z. B. \Device\HarddiskVolume3 → C:.</summary>
    private static Dictionary<string, string> DrivesByDevice()
    {
        var drives = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var target = new char[MaxDeviceNameChars];
        foreach (var root in Environment.GetLogicalDrives())
        {
            var drive = root.TrimEnd('\\');
            int length = QueryDosDevice(drive, target, target.Length);
            if (length == 0) continue;
            // Das Ergebnis ist eine Liste nullterminierter Namen; der erste ist die aktuelle Zuordnung.
            int end = Array.IndexOf(target, '\0', 0, length);
            drives.TryAdd(new string(target, 0, end < 0 ? length : end), drive);
        }
        return drives;
    }

    /// <summary>SYSTEM_PROCESS_ID_INFORMATION: Prozess-ID und ein UNICODE_STRING, dessen Puffer der Aufrufer stellt.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessIdInformation
    {
        public IntPtr ProcessId;
        public ushort Length;
        public ushort MaximumLength;
        public IntPtr Buffer;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, [Out] char[] exeName, ref int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessTimes(SafeProcessHandle process, out long creationTime, out long exitTime, out long kernelTime, out long userTime);

    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(int systemInformationClass, ref ProcessIdInformation information, int length, out int returnLength);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "QueryDosDeviceW")]
    private static extern int QueryDosDevice(string deviceName, [Out] char[] targetPath, int maxChars);
}
