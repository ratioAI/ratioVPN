using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace RatioConsole.App.Windows;

/// <summary>Zerlegt eine Befehlszeile aus den Einstellungen wie Windows selbst (Anführungszeichen, Leerzeichen in Pfaden).</summary>
public static class CommandLine
{
    /// <returns>Programm und Argumente; leer, wenn nichts Ausführbares drinsteht.</returns>
    public static IReadOnlyList<string> Split(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine)) return [];
        var argv = CommandLineToArgvW(commandLine.Trim(), out int count);
        if (argv == IntPtr.Zero) return [];
        try
        {
            var parts = new List<string>(count);
            for (int i = 0; i < count; i++) parts.Add(Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size)) ?? "");
            // Leere Argumente ("") dürfen bleiben, ein leeres Programm nicht.
            return parts.Count > 0 && parts[0].Length > 0 ? parts : [];
        }
        finally
        {
            LocalFree(argv);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CommandLineToArgvW(string lpCmdLine, out int pNumArgs);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);
}
