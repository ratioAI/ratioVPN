using System;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;

namespace RatioConsole.App.Windows;

/// <summary>
/// Prüft, wer die Pipe angelegt hat. Ratio VPN läuft als SYSTEM oder als Administrator; legt ein Programm des
/// Kontos „Konsole“ die Pipe zuerst an, könnte es einen falschen Status und einen eigenen Proxy unterschieben.
/// </summary>
internal static class PipeOwner
{
    public static bool IsTrusted(PipeStream pipe, out string owner)
    {
        try
        {
            var sid = pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
            owner = sid?.Value ?? "unbekannt";
            return sid is not null
                && (sid.IsWellKnown(WellKnownSidType.LocalSystemSid) || sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or InvalidOperationException)
        {
            owner = ex.Message;
            return false;
        }
    }
}
