using System;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;

namespace RatioVPN.App.Background;

/// <summary>
/// Rechte von %ProgramData%\RatioVPN: Besitzer Administratoren, Zugriff nur für SYSTEM und Administratoren, nichts geerbt.
/// Einen Ordner, den ein anderes Konto angelegt hat oder der umgeleitet ist, übernimmt Ratio VPN nicht: dort könnte jemand
/// Einstellungen unterschieben, die SYSTEM dann lädt.
/// </summary>
internal static class MachineFolder
{
    private const InheritanceFlags ToFilesAndFolders = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;

    private static readonly SecurityIdentifier LocalSystem = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);

    /// <summary>Legt den Ordner an oder setzt seine Rechte neu. Wirft, wenn er einem anderen Konto gehört oder umgeleitet ist.</summary>
    public static void Secure(string path)
    {
        var folder = new DirectoryInfo(path);
        if (!folder.Exists)
        {
            folder.Create(CreateSecurity());
            return;
        }
        if (IsRedirected(folder) || !IsOwnedByAdministrators(ReadSecurity(folder)))
            throw new UnauthorizedAccessException($"{path} gehört weder SYSTEM noch den Administratoren oder ist umgeleitet. Bitte prüfen und löschen.");
        folder.SetAccessControl(CreateSecurity());
    }

    /// <summary>Der Ordner existiert, ist keine Umleitung, gehört SYSTEM oder den Administratoren, und nur sie haben Zugriff.</summary>
    public static bool IsTrusted(string path)
    {
        var folder = new DirectoryInfo(path);
        if (!folder.Exists || IsRedirected(folder)) return false;
        try
        {
            var security = ReadSecurity(folder);
            return IsOwnedByAdministrators(security) && security.AreAccessRulesProtected
                && security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                    .All(rule => rule.AccessControlType == AccessControlType.Deny || IsAdministrative(rule.IdentityReference));
        }
        catch (UnauthorizedAccessException)
        {
            // Wer die Rechte nicht lesen darf, kann den Ordner auch nicht als sicher bestätigen.
            return false;
        }
    }

    private static bool IsRedirected(DirectoryInfo folder) => folder.Attributes.HasFlag(FileAttributes.ReparsePoint);

    private static DirectorySecurity ReadSecurity(DirectoryInfo folder) =>
        folder.GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);

    private static bool IsOwnedByAdministrators(DirectorySecurity security) =>
        IsAdministrative(security.GetOwner(typeof(SecurityIdentifier)));

    private static bool IsAdministrative(IdentityReference? identity) => identity == LocalSystem || identity == Administrators;

    private static DirectorySecurity CreateSecurity()
    {
        var security = new DirectorySecurity();
        security.SetOwner(Administrators);
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(LocalSystem, FileSystemRights.FullControl, ToFilesAndFolders,
            PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(Administrators, FileSystemRights.FullControl, ToFilesAndFolders,
            PropagationFlags.None, AccessControlType.Allow));
        return security;
    }
}
