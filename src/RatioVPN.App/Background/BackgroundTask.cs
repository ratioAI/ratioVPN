using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using RatioVPN.Core.Windows;

namespace RatioVPN.App.Background;

/// <summary>Die Aufgabe „Ratio VPN Hintergrund“ über schtasks.exe anlegen, abfragen, starten und löschen.</summary>
internal static class BackgroundTask
{
    private static readonly TimeSpan SchtasksTimeout = TimeSpan.FromSeconds(15);

    /// <summary>Ergebnis eines schtasks-Aufrufs; Output ist die Meldung von schtasks (für Protokoll und Konsole).</summary>
    public readonly record struct Result(bool Ok, string Output);

    public static bool Exists() => Run("/Query", "/TN", BackgroundTaskXml.TaskName).Ok;

    /// <param name="xmlPath">Aufgabe als UTF-16-Datei (<see cref="BackgroundTaskXml.Build"/>).</param>
    public static Result Create(string xmlPath) => Run("/Create", "/TN", BackgroundTaskXml.TaskName, "/XML", xmlPath, "/F");

    public static Result Start() => Run("/Run", "/TN", BackgroundTaskXml.TaskName);

    public static Result Delete() => Run("/Delete", "/TN", BackgroundTaskXml.TaskName, "/F");

    private static Result Run(params string[] arguments)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"))
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments) psi.ArgumentList.Add(argument);
        try
        {
            using var process = Process.Start(psi)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(SchtasksTimeout))
            {
                process.Kill();
                return new Result(false, "schtasks antwortet nicht");
            }
            return new Result(process.ExitCode == 0, (output.Result + error.Result).Trim());
        }
        catch (Win32Exception ex)
        {
            return new Result(false, "schtasks ließ sich nicht starten: " + ex.Message);
        }
    }
}
