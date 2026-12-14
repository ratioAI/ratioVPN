using System;
using System.Collections.Generic;
using System.IO;
using System.Security;
using Microsoft.Win32;
using RatioConsole.Core.Library;

namespace RatioConsole.App.Windows;

/// <summary>
/// Liest die Registry immer in der 64-Bit-Ansicht. Die Scanner geben Pfade mit WOW6432Node selbst an, damit beide
/// Ansichten gezielt gelesen werden und nichts von der Bitness des Prozesses abhängt.
/// </summary>
public sealed class RegistryReader : IRegistryReader
{
    public string? GetString(RegistryRoot root, string keyPath, string valueName)
    {
        try
        {
            using var key = Open(root, keyPath);
            return key?.GetValue(valueName) as string;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            // Ein gesperrter Schlüssel zählt wie ein fehlender; was dann fehlt, melden die Scanner selbst.
            return null;
        }
    }

    public IReadOnlyList<string> GetSubKeyNames(RegistryRoot root, string keyPath)
    {
        try
        {
            using var key = Open(root, keyPath);
            return key?.GetSubKeyNames() ?? [];
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            // Wie oben: gesperrt heißt für die Scanner „keine Einträge“.
            return [];
        }
    }

    private static RegistryKey? Open(RegistryRoot root, string keyPath)
    {
        var hive = root == RegistryRoot.LocalMachine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser;
        using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        return baseKey.OpenSubKey(keyPath, writable: false);
    }
}
