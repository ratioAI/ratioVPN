using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using RatioConsole.App.Shell;
using RatioConsole.Core.Diagnostics;
using RatioConsole.Core.Library;
using RatioConsole.Core.Settings;
using RatioConsole.Core.Vpn;

namespace RatioConsole.App.Services;

/// <summary>
/// Alles, was Seiten brauchen, an einer Stelle. Die Module tauschen beim Start ihre Dienste ein; die Vorschau
/// und „--demo“ nutzen die Demo-Dienste.
/// </summary>
public sealed class ConsoleContext
{
    public required AppPaths Paths { get; init; }
    public required ConsoleSettings Settings { get; init; }
    public required JsonFileStore<ConsoleSettings> SettingsStore { get; init; }
    public required FileLog Log { get; init; }
    public required ConsoleSecrets Secrets { get; init; }
    public required JsonFileStore<ConsoleSecrets> SecretsStore { get; init; }
    public required IPadHub Pads { get; init; }
    public required SoundBoard Sounds { get; init; }

    public required ILibrary Library { get; set; }
    public required IVpnBridge Vpn { get; set; }
    public required IGameLauncher Launcher { get; set; }
    public required IBrowserService Browser { get; set; }
    public required IKeyboardService Keyboard { get; set; }
    /// <summary>Lautstärke des Standard-Ausgabegeräts (Overlay, Einstellungen); ohne Demo das echte Gerät.</summary>
    public required IVolumeControl Volume { get; set; }
    /// <summary>Update-Prüfung und Download für Einstellungen → System; ohne Demo gegen die GitHub-Releases.</summary>
    public required IUpdateService Updates { get; set; }

    /// <summary>Reihen des Startbildschirms; jedes Modul trägt seine ein.</summary>
    public List<IHomeRowSource> HomeRows { get; } = [];

    /// <summary>Erstellt die Einstellungsseite (vom Einstellungsmodul gesetzt).</summary>
    public Func<ConsolePage> CreateSettingsPage { get; set; } = null!;

    /// <summary>Erstellt die Bibliotheksseite mit allen Spielen; null = noch nicht verfügbar.</summary>
    public Func<ConsolePage>? CreateLibraryPage { get; set; }

    /// <summary>Öffnet das Kontextblatt eines Spiels (Favorit, Party, Cover …); null = keine Optionen.</summary>
    public Action<GameEntry>? ShowGameOptions { get; set; }

    /// <summary>Lokales Cover eines Spiels; der Standard nimmt das eigene Cover oder das des Scanners.</summary>
    public Func<GameEntry, string?> CoverPathFor { get; set; } = _ => null;

    /// <summary>Öffnet „Spiel hinzufügen“ mit der Dateiauswahl (vom Bibliotheksmodul gesetzt).</summary>
    public Action? ShowAddGame { get; set; }

    /// <summary>Wechselt in den Desktop-Modus (vom Overlay-Modul gesetzt).</summary>
    public Action? StartDesktopMode { get; set; }

    /// <summary>Schaltet die Handy-Tastatur ein oder aus (vom Tastaturmodul gesetzt).</summary>
    public Action<bool>? SetPhoneKeyboard { get; set; }

    /// <summary>Zeigt QR-Code und Einmal-Code für die Handy-Tastatur (vom Tastaturmodul gesetzt).</summary>
    public Action? ShowPhonePairing { get; set; }

    /// <summary>Wohin Bildschirm- und Handy-Tastatur gerade tippen; der Browser setzt sein Textfeld, sonst das Vordergrundfenster.</summary>
    public Func<ITextTarget> ActiveTextTarget { get; set; } = () => new Windows.ForegroundTextTarget();

    /// <summary>Fragt einen Text ab (Bildschirmtastatur; vom Tastaturmodul gesetzt).</summary>
    public Action<TextPromptRequest>? PromptText { get; set; }

    /// <summary>Startet die Controller-Erkennung neu (nach „Joy-Cons zusammen/getrennt“).</summary>
    public Action RestartControllers { get; set; } = () => { };

    /// <summary>Läuft gerade Streaming (Edge im App-Modus)? Dann bleibt der Bildschirm an (vom Streaming-Modul gesetzt).</summary>
    public Func<bool> IsStreaming { get; set; } = () => false;

    /// <summary>Schließt laufendes Edge-Streaming; der Controller hat dort keinen eigenen Weg hinaus (vom Streaming-Modul gesetzt).</summary>
    public Func<Task>? StopStreaming { get; set; }

    /// <summary>Holt ausgeblendete Streaming-Kacheln zurück (vom Streaming-Modul gesetzt).</summary>
    public Action? ShowHiddenStreamingTiles { get; set; }

    /// <summary>Öffnet das Ein/Aus-Menü (vom Overlay-Modul gesetzt).</summary>
    public Action ShowPowerMenu { get; set; } = () => { };

    /// <summary>Wird beim Druck auf Home gerufen (vom Overlay-Modul gesetzt).</summary>
    public Action HomePressed { get; set; } = () => { };

    public INavigator Navigator { get; set; } = null!;
    public InputRouter Input { get; set; } = null!;

    /// <summary>Demo-Daten und feste Zeiten, z. B. für Vorschaubilder.</summary>
    public bool IsDemo { get; init; }

    /// <summary>Animationen aus: Sucher und Hintergrund springen sofort (Vorschau).</summary>
    public bool ReduceMotion { get; init; }

    public void SaveSecrets()
    {
        try
        {
            SecretsStore.Save(Secrets);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Log.Write($"Schlüssel nicht gespeichert: {ex.Message}");
        }
    }

    public void SaveSettings()
    {
        try
        {
            SettingsStore.Save(Settings);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Log.Write($"Einstellungen nicht gespeichert: {ex.Message}");
            Navigator?.ShowToast("Einstellungen nicht gespeichert", Theme.Icons.Warning, ToastKind.Error);
        }
    }
}
