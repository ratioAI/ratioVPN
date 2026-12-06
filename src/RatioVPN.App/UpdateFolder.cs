using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;

namespace RatioVPN.App;

/// <summary>
/// Ordner für geladene Installer. Die App läuft mit Administratorrechten und startet den Installer selbst –
/// deshalb darf er nicht im Temp-Ordner liegen, in den jedes Programm des Nutzers schreiben kann.
/// Der Ordner unter %ProgramData% gehört den Administratoren und ist nur für sie und SYSTEM beschreibbar.
/// </summary>
internal static class UpdateFolder
{
    public static string Create()
    {
        var parent = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "RatioVPN");
        var dir = Path.Combine(parent, "Update");
        Secure(parent);
        if (Directory.Exists(dir) || File.Exists(dir))
        {
            // Reste eines früheren Updates (oder etwas Untergeschobenes) entfernen; Verknüpfungen werden nicht verfolgt.
            var info = new DirectoryInfo(dir);
            if ((info.Attributes & FileAttributes.Directory) != 0 && (info.Attributes & FileAttributes.ReparsePoint) == 0) info.Delete(true);
            else File.Delete(dir);
        }
        Secure(dir);
        return dir;
    }

    private static void Secure(string path)
    {
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetOwner(admins);
        security.AddAccessRule(new FileSystemAccessRule(admins, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(system, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(users, FileSystemRights.ReadAndExecute, inherit, PropagationFlags.None, AccessControlType.Allow));

        var info = new DirectoryInfo(path);
        if (info.Exists)
        {
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Der Update-Ordner ist eine Verknüpfung: " + path);
            info.SetAccessControl(security);
        }
        else
        {
            security.CreateDirectory(path);
        }
    }
}
