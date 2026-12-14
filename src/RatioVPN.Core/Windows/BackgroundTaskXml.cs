using System.Xml.Linq;

namespace RatioVPN.Core.Windows;

/// <summary>
/// Aufgabe „Ratio VPN Hintergrund“ für <c>schtasks /Create /XML</c>: als SYSTEM beim Systemstart, höchste Rechte, ohne Zeitlimit.
/// Der Neustart bei Fehler (jede Minute, dreimal) greift nur, wenn sich der Prozess nicht starten lässt; scheitert danach die
/// Paketumleitung, versucht es der Hintergrund selbst erneut. Plattformneutral, nur Text.
/// </summary>
public static class BackgroundTaskXml
{
    public const string TaskName = "Ratio VPN Hintergrund";
    public const string Argument = "--hintergrund";

    private const string TaskNamespace = "http://schemas.microsoft.com/windows/2004/02/mit/task";
    private const string SchemaVersion = "1.2";
    private const string LocalSystemSid = "S-1-5-18";
    private const string PrincipalId = "System";
    private const string NoTimeLimit = "PT0S";
    private const string RestartInterval = "PT1M";
    private const int RestartCount = 3;
    /// <summary>Normale Prozesspriorität; der Standard der Aufgabenplanung (7) wäre „niedriger als normal“ – zu wenig für den Paketweg.</summary>
    private const int NormalPriority = 4;

    /// <summary>XML in UTF-16, wie schtasks es erwartet (die Datei muss ebenfalls UTF-16 sein).</summary>
    public static string Build(string exePath)
    {
        XNamespace ns = TaskNamespace;
        XElement Flag(string name, bool value) => new(ns + name, value ? "true" : "false");

        var task = new XElement(ns + "Task", new XAttribute("version", SchemaVersion),
            new XElement(ns + "RegistrationInfo",
                new XElement(ns + "Description", "Ratio VPN ohne Fenster für Ratio Console")),
            new XElement(ns + "Triggers",
                new XElement(ns + "BootTrigger", Flag("Enabled", true))),
            new XElement(ns + "Principals",
                new XElement(ns + "Principal", new XAttribute("id", PrincipalId),
                    new XElement(ns + "UserId", LocalSystemSid),
                    new XElement(ns + "RunLevel", "HighestAvailable"))),
            new XElement(ns + "Settings",
                new XElement(ns + "MultipleInstancesPolicy", "IgnoreNew"),
                Flag("DisallowStartIfOnBatteries", false),
                Flag("StopIfGoingOnBatteries", false),
                Flag("AllowHardTerminate", true),
                Flag("StartWhenAvailable", true),
                Flag("AllowStartOnDemand", true),
                Flag("Enabled", true),
                new XElement(ns + "ExecutionTimeLimit", NoTimeLimit),
                new XElement(ns + "Priority", NormalPriority),
                new XElement(ns + "RestartOnFailure",
                    new XElement(ns + "Interval", RestartInterval),
                    new XElement(ns + "Count", RestartCount))),
            new XElement(ns + "Actions", new XAttribute("Context", PrincipalId),
                new XElement(ns + "Exec",
                    new XElement(ns + "Command", $"\"{exePath}\""),
                    new XElement(ns + "Arguments", Argument))));
        return new XDeclaration("1.0", "UTF-16", null) + Environment.NewLine + task;
    }
}
