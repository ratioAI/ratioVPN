using System;
using System.IO;
using System.Security;
using Microsoft.Win32;
using RatioConsole.Core.Diagnostics;

namespace RatioConsole.Watchdog;

/// <summary>
/// Der Explorer baut Taskleiste und Startmenü nur auf, wenn er selbst als Shell eingetragen ist. Desktop-Modus und
/// Notlösung stellen den eigenen Shell-Wert deshalb kurz auf explorer.exe; bliebe er stehen, landete die nächste
/// Anmeldung im Desktop, und der Wächter setzt ihn auf sich zurück.
/// </summary>
internal sealed class ShellRepair
{
    /// <summary>So lange braucht der Explorer, bis er den Shell-Wert gelesen hat (wie im Desktop-Modus der Konsole).</summary>
    public static readonly TimeSpan ExplorerReadDelay = TimeSpan.FromSeconds(5);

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
        if (TryWriteShell($"\"{_ownPath}\"")) _log.Write("Shell-Wert stand noch auf explorer.exe und zeigt wieder auf den Wächter");
    }

    /// <returns>true, wenn der Wert jetzt auf explorer.exe steht; danach setzt <see cref="RepairAfterConsoleExit"/> ihn zurück.</returns>
    public bool TrySwitchToExplorer() => _isConfiguredShell && TryWriteShell(ExplorerShell);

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

    private bool TryWriteShell(string value)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(WinlogonKey, writable: true);
            key.SetValue(ShellValueName, value, RegistryValueKind.String);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            _log.Write($"Shell-Wert nicht auf {value} gesetzt: {ex.Message}");
            return false;
        }
    }
}
