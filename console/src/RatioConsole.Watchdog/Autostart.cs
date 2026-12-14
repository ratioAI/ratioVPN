using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using Microsoft.Win32;
using RatioConsole.App.Windows;
using RatioConsole.Core.Diagnostics;
using RatioConsole.Core.Settings;

namespace RatioConsole.Watchdog;

/// <summary>Steam und die Autostart-Programme aus den Einstellungen; Fehler werden protokolliert, nie geworfen.</summary>
internal static class Autostart
{
    private const string SteamKey = @"Software\Valve\Steam";
    private const string SteamExeValue = "SteamExe";
    private const string ShortcutExtension = ".lnk";

    public static void Run(SystemSettings settings, FileLog log)
    {
        if (settings.StartSteamSilently) StartSteam(log);
        foreach (var entry in settings.AutostartPrograms ?? [])
            StartProgram(entry, log);
    }

    private static void StartSteam(FileLog log)
    {
        var steam = FindSteam(log);
        if (steam is null) return;
        var start = new ProcessStartInfo(steam) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(steam) };
        start.ArgumentList.Add("-silent");
        Start(start, "Steam", log);
    }

    /// <summary>Steam schreibt den Pfad mit Schrägstrichen; ohne vorhandene exe gilt Steam als nicht installiert.</summary>
    private static string? FindSteam(FileLog log)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(SteamKey);
            if (key?.GetValue(SteamExeValue) is not string value || !Path.IsPathFullyQualified(value)) return null;
            var path = Path.GetFullPath(value);
            return File.Exists(path) && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? path : null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException or ArgumentException)
        {
            log.Write($"Steam-Pfad nicht lesbar: {ex.Message}");
            return null;
        }
    }

    /// <summary>Ein Eintrag ist eine Befehlszeile; Verknüpfungen (.lnk) löst nur die Windows-Shell auf.</summary>
    private static void StartProgram(string? entry, FileLog log)
    {
        var parts = CommandLine.Split(entry);
        if (parts.Count == 0) return;
        var program = parts[0];
        bool isShortcut = program.EndsWith(ShortcutExtension, StringComparison.OrdinalIgnoreCase);
        var start = new ProcessStartInfo(program) { UseShellExecute = isShortcut };
        if (Path.IsPathFullyQualified(program)) start.WorkingDirectory = Path.GetDirectoryName(program);
        for (int i = 1; i < parts.Count; i++) start.ArgumentList.Add(parts[i]);
        Start(start, Path.GetFileName(program), log);
    }

    private static void Start(ProcessStartInfo start, string name, FileLog log)
    {
        try
        {
            using var process = Process.Start(start);
            log.Write($"Autostart: {name} gestartet");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            log.Write($"Autostart: {name} nicht gestartet: {ex.Message}");
        }
    }
}
