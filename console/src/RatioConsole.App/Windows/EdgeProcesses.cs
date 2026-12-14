using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using RatioConsole.Core.Streaming;

namespace RatioConsole.App.Windows;

/// <summary>
/// Sucht laufende Edge-Prozesse eines Profilordners über ihre Kommandozeile. Die liest Windows ab 8.1 mit
/// NtQueryInformationProcess aus, ohne WMI und ohne weitere Pakete.
/// </summary>
internal static class EdgeProcesses
{
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const int ProcessCommandLineInformation = 60;
    /// <summary>Eine Kommandozeile hat höchstens 32767 Zeichen; mehr Speicher fordert nur ein Fehler an.</summary>
    private const int MaxBufferBytes = 128 * 1024;

    /// <summary>Läuft noch ein msedge.exe mit diesem Profilordner? Prozesse anderer Benutzer zählen nicht.</summary>
    public static bool AnyUsing(string profileDirectory)
    {
        var found = FindUsing(profileDirectory);
        foreach (var process in found) process.Dispose();
        return found.Count > 0;
    }

    /// <summary>Alle msedge.exe mit diesem Profilordner; der Aufrufer gibt sie frei.</summary>
    public static List<Process> FindUsing(string profileDirectory)
    {
        var matches = new List<Process>();
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(EdgeLocator.ExecutableName)))
        {
            if (ReadCommandLine(process.Id) is { } commandLine && EdgeArguments.UsesProfile(commandLine, profileDirectory)) matches.Add(process);
            else process.Dispose();
        }
        return matches;
    }

    /// <returns>Die Kommandozeile oder null, wenn Windows sie nicht herausgibt (beendet, anderer Benutzer).</returns>
    private static string? ReadCommandLine(int processId)
    {
        using var handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (handle.IsInvalid) return null;
        // Der erste Aufruf liefert nur die nötige Größe.
        NtQueryInformationProcess(handle, ProcessCommandLineInformation, IntPtr.Zero, 0, out int size);
        if (size < Marshal.SizeOf<UnicodeString>() || size > MaxBufferBytes) return null;
        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (NtQueryInformationProcess(handle, ProcessCommandLineInformation, buffer, size, out _) < 0) return null;
            var text = Marshal.PtrToStructure<UnicodeString>(buffer);
            return text.Buffer == IntPtr.Zero ? null : Marshal.PtrToStringUni(text.Buffer, text.Length / sizeof(char));
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString
    {
        /// <summary>Länge in Bytes ohne abschließende Null.</summary>
        public ushort Length;
        public ushort MaximumLength;
        public IntPtr Buffer;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, int processId);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(SafeProcessHandle processHandle, int processInformationClass,
        IntPtr processInformation, int processInformationLength, out int returnLength);
}
