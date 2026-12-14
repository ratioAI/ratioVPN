using System;
using System.IO;
using System.Security;
using Microsoft.Win32;
using RatioConsole.App.Services;
using RatioConsole.Core.Audio;
using RatioConsole.Core.Diagnostics;

namespace RatioConsole.App.Windows;

/// <summary>
/// Schreibt die Lippensynchron-Verzögerung in die Datei, die setup-console.ps1 in Equalizer APO eingebunden hat. Meist
/// fehlt dem Konto dafür das Schreibrecht; dann trägt setup-console.ps1 den gespeicherten Wert bei seinem nächsten Lauf ein.
/// </summary>
public sealed class EqualizerApo : IEqualizerApo
{
    private const string RegistryKey = @"SOFTWARE\EqualizerAPO";
    private const string ConfigPathValue = "ConfigPath";

    private readonly FileLog _log;

    public EqualizerApo(FileLog log) => _log = log;

    public bool TrySetDelay(int delayMs)
    {
        var path = Path.Combine(ConfigDirectory(), EqualizerApoFile.FileName);
        try
        {
            EqualizerApoFile.Write(path, delayMs);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Write($"Equalizer APO: {path} nicht beschreibbar ({ex.Message})");
            return false;
        }
    }

    /// <summary>Wie setup-console.ps1: der Ordner aus der Registry, sonst der Standardort unter Programme.</summary>
    private string ConfigDirectory()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(RegistryKey);
            if (key?.GetValue(ConfigPathValue) is string path && Path.IsPathFullyQualified(path)) return path;
        }
        catch (SecurityException ex)
        {
            _log.Write($"Equalizer APO: Registry nicht lesbar ({ex.Message})");
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "EqualizerAPO", "config");
    }
}
