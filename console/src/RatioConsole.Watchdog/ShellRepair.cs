using System;
using System.IO;
using System.Security;
using Microsoft.Win32;
using RatioConsole.Core.Diagnostics;

namespace RatioConsole.Watchdog;

/// <summary>
/// Der Desktop-Modus der Konsole stellt den eigenen Shell-Wert für einige Sekunden auf explorer.exe. Endet die
/// Konsole in dieser Zeit, bliebe der Wert stehen und die nächste Anmeldung landete im Desktop; der Wächter setzt
/// ihn dann auf sich zurück.
/// </summary>
internal sealed class ShellRepair
{
    private const string WinlogonKey = @"Software\Microsoft\Windows NT\CurrentVersion\Winlogon";
    private const string ShellValueName = "Shell";
    private const string ExplorerShell = "explorer.exe";

    private readonly FileLog _log;
    private readonly string _ownPath = Environment.ProcessPath ?? "";
    private readonly bool _isConfiguredShell;

    public ShellRepair(FileLog log)
    {
        _log = log;
        // Nur ein Konto, in dem der Wächter wirklich die Shell ist, wird je angefasst (nicht beim Testen am eigenen Konto).
        _isConfiguredShell = _ownPath.Length > 0 && IsOwnPath(ReadShell());
    }

    public void RepairAfterConsoleExit()
    {
        if (!_isConfiguredShell) return;
        if (!string.Equals(ReadShell(), ExplorerShell, StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(WinlogonKey, writable: true);
            key.SetValue(ShellValueName, $"\"{_ownPath}\"", RegistryValueKind.String);
            _log.Write("Shell-Wert stand noch auf explorer.exe und zeigt wieder auf den Wächter");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            _log.Write($"Shell-Wert nicht zurückgesetzt: {ex.Message}");
        }
    }

    private bool IsOwnPath(string? shell) =>
        shell is not null && string.Equals(shell.Trim().Trim('"'), _ownPath, StringComparison.OrdinalIgnoreCase);

    private string? ReadShell()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(WinlogonKey);
            return key?.GetValue(ShellValueName) as string;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            _log.Write($"Shell-Wert nicht lesbar: {ex.Message}");
            return null;
        }
    }
}
