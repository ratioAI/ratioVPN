using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using RatioConsole.App.Services;
using RatioConsole.App.Shell;
using RatioConsole.App.Theme;

namespace RatioConsole.App.Windows;

/// <summary>
/// Desktop-Modus: Der Explorer startet nur dann mit Taskleiste und Desktop, wenn er selbst als Shell eingetragen ist.
/// Deshalb steht der eigene Shell-Wert kurz auf explorer.exe und wird nach dem Start zurückgesetzt, damit die
/// nächste Anmeldung wieder in der Konsole landet.
/// </summary>
public sealed class DesktopMode
{
    public const string WinlogonKey = @"Software\Microsoft\Windows NT\CurrentVersion\Winlogon";
    public const string ShellValueName = "Shell";
    public const string ExplorerShell = "explorer.exe";
    private static readonly TimeSpan RestoreDelay = TimeSpan.FromSeconds(5);

    private readonly ConsoleContext _context;
    private readonly Window _console;
    private bool _isSwitching;

    public DesktopMode(ConsoleContext context, Window console)
    {
        _context = context;
        _console = console;
    }

    public void Start()
    {
        if (_isSwitching) return;
        _ = SwitchAsync();
    }

    private async Task SwitchAsync()
    {
        ShellEntry previous;
        try
        {
            previous = ReadShell();
            WriteShell(new ShellEntry(ExplorerShell, RegistryValueKind.String));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            Fail("Shell-Wert nicht änderbar", ex);
            return;
        }

        _isSwitching = true;
        try
        {
            StartExplorer();
            _console.WindowState = WindowState.Minimized;
            await Task.Delay(RestoreDelay);
        }
        catch (Win32Exception ex)
        {
            Fail("Explorer nicht gestartet", ex);
        }
        finally
        {
            RestoreShell(previous);
            _isSwitching = false;
        }
    }

    private static void StartExplorer()
    {
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), ExplorerShell);
        using var process = Process.Start(new ProcessStartInfo(explorer) { UseShellExecute = false });
    }

    private void RestoreShell(ShellEntry previous)
    {
        try
        {
            WriteShell(previous);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            // Bleibt explorer.exe stehen, startet die nächste Anmeldung im Desktop statt in der Konsole.
            Fail("Shell-Wert nicht zurückgesetzt", ex);
        }
    }

    private static ShellEntry ReadShell()
    {
        using var key = Registry.CurrentUser.OpenSubKey(WinlogonKey);
        if (key?.GetValue(ShellValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string value)
            return new ShellEntry(null, RegistryValueKind.String);
        return new ShellEntry(value, key.GetValueKind(ShellValueName));
    }

    /// <summary>Ohne früheren Wert wird der Eintrag gelöscht, damit wieder der Shell-Wert des Systems gilt.</summary>
    private static void WriteShell(ShellEntry entry)
    {
        using var key = Registry.CurrentUser.CreateSubKey(WinlogonKey, writable: true);
        if (entry.Value is null) key.DeleteValue(ShellValueName, throwOnMissingValue: false);
        else key.SetValue(ShellValueName, entry.Value, entry.Kind);
    }

    private void Fail(string message, Exception ex)
    {
        _context.Log.Write($"Desktop-Modus: {message}: {ex.Message}");
        _context.Navigator.ShowToast("Desktop-Modus fehlgeschlagen", Icons.Desktop, ToastKind.Error);
    }

    private readonly record struct ShellEntry(string? Value, RegistryValueKind Kind);
}
