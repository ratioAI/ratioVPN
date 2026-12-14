using System;
using System.Collections.Generic;
using System.IO;
using System.Security;
using Microsoft.Win32;

namespace RatioConsole.App.Windows;

/// <summary>Findet msedge.exe: erst über „App Paths“ in der Registry, dann im üblichen Installationsordner.</summary>
internal static class EdgeLocator
{
    public const string ExecutableName = "msedge.exe";
    private const string AppPathsKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + ExecutableName;

    /// <returns>Vollständiger Pfad oder null, wenn Edge nicht installiert ist.</returns>
    public static string? Find()
    {
        foreach (var candidate in Candidates())
        {
            if (IsEdge(candidate)) return candidate;
        }
        return null;
    }

    private static IEnumerable<string> Candidates()
    {
        if (ReadAppPath(RegistryHive.CurrentUser, RegistryView.Default) is { } user) yield return user;
        if (ReadAppPath(RegistryHive.LocalMachine, RegistryView.Registry64) is { } machine) yield return machine;
        if (ReadAppPath(RegistryHive.LocalMachine, RegistryView.Registry32) is { } machine32) yield return machine32;
        foreach (var folder in new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles })
        {
            string root = Environment.GetFolderPath(folder);
            if (root.Length > 0) yield return Path.Combine(root, "Microsoft", "Edge", "Application", ExecutableName);
        }
    }

    private static string? ReadAppPath(RegistryHive hive, RegistryView view)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var key = root.OpenSubKey(AppPathsKey);
            return (key?.GetValue(null) as string)?.Trim().Trim('"');
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            // Ohne Leserecht auf den Schlüssel bleibt der übliche Installationsordner.
            return null;
        }
    }

    /// <summary>Der Registry-Wert kann alles enthalten; gestartet wird nur eine vorhandene msedge.exe mit vollem Pfad.</summary>
    private static bool IsEdge(string path) =>
        Path.IsPathFullyQualified(path)
        && string.Equals(Path.GetFileName(path), ExecutableName, StringComparison.OrdinalIgnoreCase)
        && File.Exists(path);
}
