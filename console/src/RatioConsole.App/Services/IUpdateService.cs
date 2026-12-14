using System;
using System.Threading.Tasks;
using RatioConsole.Core.Updates;

namespace RatioConsole.App.Services;

public enum UpdateState
{
    /// <summary>Noch nicht geprüft, oder die Prüfung ging nicht (offline, Ratenlimit); wird nicht gemeldet.</summary>
    Unknown,
    Checking,
    UpToDate,
    Available,
    Downloading,
    /// <summary>Geladen und geprüft; der Wächter spielt es beim nächsten Start ein.</summary>
    ReadyAfterRestart,
    /// <summary>Download oder Prüfung des Pakets ging schief; <see cref="IUpdateService.Problem"/> nennt den Grund.</summary>
    Failed,
}

/// <summary>Updates der Konsole für Einstellungen → System. Aufrufe und <see cref="Changed"/> auf dem UI-Thread.</summary>
public interface IUpdateService
{
    UpdateState State { get; }
    ConsoleVersion CurrentVersion { get; }
    ConsoleVersion? AvailableVersion { get; }

    /// <summary>Darf geladen werden? Nur bei gültiger Signatur; sonst steht nur „Update verfügbar“ da.</summary>
    bool CanInstall { get; }

    /// <summary>Kurzer Grund, z. B. „Update ist nicht signiert“; sonst null.</summary>
    string? Problem { get; }

    /// <summary>Fortschritt in Prozent, solange <see cref="State"/> Downloading ist.</summary>
    int DownloadPercent { get; }

    event Action? Changed;

    /// <summary>Fragt GitHub nach einer neueren Version; wirft nie.</summary>
    Task CheckAsync();

    /// <summary>Lädt das angebotene Update, prüft es und legt es für den Wächter ab; wirft nie.</summary>
    Task DownloadAsync();
}
