using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using RatioConsole.App.Overlay;
using RatioConsole.App.Pages;
using RatioConsole.App.Shell;
using RatioConsole.App.Theme;
using RatioConsole.App.Windows;

namespace RatioConsole.App.Services;

/// <summary>
/// Was Overlay und Ein/Aus am System auslösen: Screenshot, Clip, Medientasten, Bildschirm aus, Neustart,
/// Herunterfahren und Desktop-Modus. In der Vorschau und mit „--demo“ erscheint nur eine Meldung.
/// </summary>
public sealed class SystemActions
{
    private readonly ConsoleContext _context;
    private readonly ScreenBlanker _blanker;

    public SystemActions(ConsoleContext context, ScreenBlanker blanker)
    {
        _context = context;
        _blanker = blanker;
    }

    public void TakeScreenshot() => Capture(_context.Settings.System.ScreenshotCommand, "Screenshot", Icons.Camera,
        InputSender.VK_LWIN, InputSender.VK_MENU, InputSender.VK_SNAPSHOT);

    /// <summary>Die Game Bar speichert mit Win+Alt+G die letzten Sekunden, wenn Hintergrundaufnahme an ist (schaltet das Setup ein).</summary>
    public void SaveClip() => Capture(_context.Settings.System.ClipCommand, "Clip", Icons.Record,
        InputSender.VK_LWIN, InputSender.VK_MENU, InputSender.VK_G);

    public void PreviousTrack() => PressMediaKey(InputSender.VK_MEDIA_PREV_TRACK);

    public void PlayPause() => PressMediaKey(InputSender.VK_MEDIA_PLAY_PAUSE);

    public void NextTrack() => PressMediaKey(InputSender.VK_MEDIA_NEXT_TRACK);

    public void Run(PowerChoice choice)
    {
        switch (choice)
        {
            case PowerChoice.ScreenOff:
                _blanker.Blank();
                break;
            case PowerChoice.Restart:
                Shutdown("/r", PowerChoices.Title(choice));
                break;
            case PowerChoice.Shutdown:
                Shutdown("/s", PowerChoices.Title(choice));
                break;
            case PowerChoice.DesktopMode:
                _context.StartDesktopMode?.Invoke();
                break;
        }
    }

    private void Capture(string? command, string label, string glyph, params ushort[] chord)
    {
        if (_context.IsDemo)
        {
            ShowDemo(label);
            return;
        }
        if (!string.IsNullOrWhiteSpace(command))
        {
            if (RunCommand(command, label)) _context.Navigator.ShowToast(label, glyph, ToastKind.Success);
            return;
        }
        InputSender.PressChord(chord);
        // Ob die Game Bar etwas gespeichert hat, erfährt die Konsole nicht; ohne Hintergrundaufnahme speichert sie nichts.
        _context.Navigator.ShowToast($"{label} angefordert", glyph);
    }

    /// <summary>Eigenes Kommando aus den Einstellungen (z. B. °rec), ohne Shell zerlegt und gestartet.</summary>
    private bool RunCommand(string command, string label)
    {
        var parts = CommandLine.Split(command);
        if (parts.Count == 0) return Fail(label, "leeres Kommando");
        var start = new ProcessStartInfo(parts[0]) { UseShellExecute = false };
        for (int i = 1; i < parts.Count; i++) start.ArgumentList.Add(parts[i]);
        try
        {
            using var process = Process.Start(start);
            return true;
        }
        catch (Win32Exception ex)
        {
            return Fail(label, ex.Message);
        }
    }

    private void PressMediaKey(ushort key)
    {
        if (_context.IsDemo) return;
        InputSender.PressKey(key);
    }

    private void Shutdown(string mode, string label)
    {
        if (_context.IsDemo)
        {
            ShowDemo(label);
            return;
        }
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add(mode);
        start.ArgumentList.Add("/t");
        start.ArgumentList.Add("0");
        try
        {
            using var process = Process.Start(start);
        }
        catch (Win32Exception ex)
        {
            Fail(label, ex.Message);
        }
    }

    private void ShowDemo(string label) => _context.Navigator.ShowToast($"{label} (Demo)", Icons.Info);

    private bool Fail(string label, string reason)
    {
        _context.Log.Write($"{label} fehlgeschlagen: {reason}");
        _context.Navigator.ShowToast($"{label} fehlgeschlagen", Icons.Warning, ToastKind.Error);
        return false;
    }
}
