using System;
using System.Threading.Tasks;
using RatioConsole.Core.Library;

namespace RatioConsole.App.Services;

/// <summary>Startet Spiele und verfolgt, ob gerade eines läuft.</summary>
public interface IGameLauncher
{
    GameEntry? RunningGame { get; }
    DateTimeOffset? RunningSince { get; }

    /// <summary>Ein Spiel wurde gestartet oder ist beendet. Kommt auf dem UI-Thread.</summary>
    event Action? RunningGameChanged;

    Task LaunchAsync(GameEntry game);

    /// <summary>Beendet das laufende Spiel: erst das Fenster schließen, nach einer Frist die Prozesse.</summary>
    Task StopRunningGameAsync();
}

public enum BrowserMode
{
    Normal,
    /// <summary>Für TV-Oberflächen wie youtube.com/tv: kein Zeiger, das Steuerkreuz sendet Pfeiltasten.</summary>
    Tv,
}

public interface IBrowserService
{
    /// <summary>Öffnet den Browser; ohne Adresse die Startseite mit Suchfeld und Schnellkacheln.</summary>
    void Open(string? url = null, BrowserMode mode = BrowserMode.Normal);
}

/// <summary>Bildschirmtastatur außerhalb des Browsers (über Spielen und Launchern).</summary>
public interface IKeyboardService
{
    bool IsSystemKeyboardOpen { get; }
    void ShowSystemKeyboard();
    void HideSystemKeyboard();
}
