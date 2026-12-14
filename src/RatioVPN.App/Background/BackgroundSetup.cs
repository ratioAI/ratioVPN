using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using RatioVPN.Core.Settings;
using RatioVPN.Core.Windows;

namespace RatioVPN.App.Background;

/// <summary>
/// „--hintergrund-einrichten“ und „--hintergrund-entfernen“ (als Administrator, etwa aus dem Setup-Skript der Konsole): zieht
/// die Einstellungen zwischen Benutzerprofil und %ProgramData%\RatioVPN um und legt die Aufgabe „Ratio VPN Hintergrund“ an
/// oder löscht sie. Ergebnisse gehen auf die Standardausgabe und ins Protokoll; Exit-Code 0 = erledigt, 1 = fehlgeschlagen.
/// </summary>
internal static class BackgroundSetup
{
    public const string InstallArgument = "--hintergrund-einrichten";
    public const string RemoveArgument = "--hintergrund-entfernen";

    private const int Success = 0;
    private const int Failure = 1;
    private const int AttachParentProcess = -1;
    private const int StandardOutput = -11;
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(200);

    [DllImport("kernel32.dll")] private static extern bool AttachConsole(int processId);
    [DllImport("kernel32.dll")] private static extern IntPtr GetStdHandle(int handle);

    public static int Install() => RunReported(InstallSteps);

    public static int Remove() => RunReported(RemoveSteps);

    /// <summary>Läuft aus einem Skript ohne Fenster: jeder Fehler muss als Exit-Code enden, sonst wartet das Skript ewig.</summary>
    private static int RunReported(Func<int> steps)
    {
        ConnectConsole();
        try
        {
            return steps();
        }
        catch (Exception ex)
        {
            return Fail($"{ex.GetType().Name}: {ex.Message}");
        }
    }

    private static int InstallSteps()
    {
        var exe = Environment.ProcessPath;
        if (exe == null) return Fail("Pfad von RatioVPN.exe unbekannt");
        var machineFolder = SettingsLocation.MachineFolder;
        MachineFolder.Secure(machineFolder);
        // Legt ein anderes Konto den Ordner zwischen Prüfen und Anlegen an, gehören ihm Ordner und Schlüssel.
        if (!MachineFolder.IsTrusted(machineFolder)) return Fail($"{machineFolder} ließ sich nicht absichern. Bitte prüfen und löschen.");
        StopRunningRatioVpn();
        var markerPath = SettingsLocation.MarkerPath(machineFolder);
        var result = BackgroundSettings.Install(new SettingsStore(SettingsLocation.User.SettingsPath),
            new SettingsStore(SettingsLocation.Machine.SettingsPath), BackgroundMarker.Read(markerPath),
            new DpapiProtector(), new MachineDpapiProtector(), DateTime.Now);
        ReportSkipped(result.Skipped);
        if (result.BackupPath != null) Report("Vorhandene Maschinen-Einstellungen gesichert: " + result.BackupPath);

        var created = CreateTask(machineFolder, exe);
        if (!created.Ok) return Fail("Aufgabe ließ sich nicht anlegen: " + created.Output);
        result.Marker.Write(markerPath);
        Report(result.Kept
            ? $"Schon eingerichtet: {result.Settings.Tunnels.Count} Verbindungen in {machineFolder} bleiben, Aufgabe „{BackgroundTaskXml.TaskName}“ erneuert, Ratio Console erlaubt"
            : $"Eingerichtet: {result.Settings.Tunnels.Count} Verbindungen in {machineFolder}, Aufgabe „{BackgroundTaskXml.TaskName}“ angelegt, Ratio Console erlaubt");
        StartUnlessRunning();
        return Success;
    }

    private static int RemoveSteps()
    {
        var machineFolder = SettingsLocation.MachineFolder;
        StopRunningRatioVpn();
        if (BackgroundTask.Exists())
        {
            var deleted = BackgroundTask.Delete();
            if (!deleted.Ok) return Fail("Aufgabe ließ sich nicht löschen: " + deleted.Output);
        }
        var machinePath = SettingsLocation.Machine.SettingsPath;
        if (!MachineFolder.IsTrusted(machineFolder) || !File.Exists(machinePath))
        {
            Report("Aufgabe entfernt; Maschinen-Einstellungen gibt es keine");
            return Success;
        }
        var markerPath = SettingsLocation.MarkerPath(machineFolder);
        var machineStore = new SettingsStore(machinePath);
        var user = BackgroundSettings.Remove(machineStore, new SettingsStore(SettingsLocation.User.SettingsPath),
            BackgroundMarker.Read(markerPath), new MachineDpapiProtector(), new DpapiProtector(), out var skipped);
        ReportSkipped(skipped);
        // Maschinen-Schlüssel dürfen nicht liegen bleiben; das Protokoll bleibt für spätere Fragen.
        File.Delete(markerPath);
        File.Delete(machinePath);
        File.Delete(machineStore.ExtrasPath);
        foreach (var backup in BackgroundSettings.Backups(machinePath)) File.Delete(backup);
        Report($"Entfernt: {user.Tunnels.Count} Verbindungen zurück in {SettingsLocation.UserFolder}; Ratio Console "
            + (user.ConsoleBridgeEnabled ? "bleibt erlaubt" : "nicht mehr erlaubt") + " wie vor der Einrichtung");
        if (IsRatioVpnRunning()) Report("Ratio VPN läuft noch mit den alten Einstellungen; nach einem Neustart nutzt es das Benutzerprofil");
        return Success;
    }

    /// <summary>
    /// Ein laufendes Ratio VPN schreibt sonst weiter an den alten Ort: der Hintergrund beim nächsten Speichern, eine Oberfläche
    /// bis zu ihrem Ende. Beenden wie der Installer; den Hintergrund startet das Einrichten danach selbst.
    /// </summary>
    private static void StopRunningRatioVpn()
    {
        if (!IsRatioVpnRunning()) return;
        // Der Hintergrund hat ein eigenes Signal; die Oberfläche (auch eine ältere Version) beendet sich auf das allgemeine.
        if (!BackgroundMode.RequestStop()) SignalExit();
        if (!WaitUntilExited(StopTimeout))
            throw new IOException("Ratio VPN hat sich nicht beendet. Bitte über das Symbol neben der Uhr → Beenden schließen und erneut versuchen.");
        Report("Laufendes Ratio VPN beendet");
    }

    private static void SignalExit()
    {
        if (!EventWaitHandle.TryOpenExisting(App.ExitEventName, out var exit)) return;
        using (exit) exit.Set();
    }

    /// <summary>Die Instanz-Sperre verschwindet erst mit dem Prozess, der sie hält.</summary>
    private static bool WaitUntilExited(TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (IsRatioVpnRunning())
        {
            if (DateTime.UtcNow >= until) return false;
            Thread.Sleep(PollInterval);
        }
        return true;
    }

    /// <summary>Die Aufgabe läuft als SYSTEM: ihre Datei wird neu angelegt (nie eine vorhandene überschrieben) und gleich wieder gelöscht.</summary>
    private static BackgroundTask.Result CreateTask(string machineFolder, string exe)
    {
        var xmlPath = Path.Combine(machineFolder, $"aufgabe-{Guid.NewGuid():N}.xml");
        using (var file = new FileStream(xmlPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(file, Encoding.Unicode))
            writer.Write(BackgroundTaskXml.Build(exe));
        try
        {
            return BackgroundTask.Create(xmlPath);
        }
        finally
        {
            File.Delete(xmlPath);
        }
    }

    /// <summary>Sofort starten, damit Ratio Console ohne Neustart läuft; eine offene Oberfläche startet die Aufgabe beim Schließen.</summary>
    private static void StartUnlessRunning()
    {
        if (IsRatioVpnRunning())
        {
            Report("Ratio VPN läuft gerade mit Oberfläche; der Hintergrund startet, wenn sie geschlossen wird");
            return;
        }
        var started = BackgroundTask.Start();
        Report(started.Ok ? "Hintergrund gestartet" : "Hintergrund startet beim nächsten Systemstart: " + started.Output);
    }

    private static bool IsRatioVpnRunning()
    {
        if (!Mutex.TryOpenExisting(App.MutexName, out var running)) return false;
        running.Dispose();
        return true;
    }

    private static void ReportSkipped(IEnumerable<string> skipped)
    {
        foreach (var entry in skipped) Report("Verbindung unverändert übernommen, Schlüssel nicht lesbar: " + entry);
    }

    private static int Fail(string reason)
    {
        Report("Fehlgeschlagen: " + reason);
        return Failure;
    }

    private static void Report(string text)
    {
        Console.Out.WriteLine(text);
        App.Log("Hintergrund einrichten: " + text);
    }

    /// <summary>RatioVPN.exe hat kein eigenes Konsolenfenster: ohne Umleitung in die Konsole des Aufrufers schreiben.</summary>
    private static void ConnectConsole()
    {
        if (GetStdHandle(StandardOutput) == IntPtr.Zero) AttachConsole(AttachParentProcess);
    }
}
