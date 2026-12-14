using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using RatioConsole.Core.Library;

namespace RatioConsole.App.Windows;

/// <summary>
/// Laufende Prozesse mit Programmpfad und Startzeit, so weit Windows sie einem Standardkonto verrät. Prozesse anderer
/// Konten und des Systems lassen sich nicht öffnen; sie fehlen in der Liste, was für die Spielerkennung reicht.
/// </summary>
public static class ProcessSnapshot
{
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const int InitialProcessCapacity = 1024;
    /// <summary>Längster Pfad, den Windows mit dem Präfix \\?\ erlaubt.</summary>
    private const int MaxPathChars = 32767;
    private const string ConsentProcessName = "consent";

    public static IReadOnlyList<ProcessInfo> Take()
    {
        var processes = new List<ProcessInfo>();
        var pathBuffer = new char[MaxPathChars];
        foreach (int id in EnumerateProcessIds())
        {
            if (ReadProcess(id, pathBuffer) is { } process) processes.Add(process);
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

    private static int[] EnumerateProcessIds()
    {
        var ids = new int[InitialProcessCapacity];
        while (true)
        {
            if (!K32EnumProcesses(ids, ids.Length * sizeof(int), out int bytes)) return [];
            int count = bytes / sizeof(int);
            if (count < ids.Length) return ids[..count];
            ids = new int[ids.Length * 2];
        }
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

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool K32EnumProcesses([Out] int[] processIds, int arraySizeBytes, out int bytesReturned);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, [Out] char[] exeName, ref int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessTimes(SafeProcessHandle process, out long creationTime, out long exitTime, out long kernelTime, out long userTime);
}
