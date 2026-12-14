using System;
using RatioConsole.Core.Library;

namespace RatioConsole.App.Windows;

/// <summary>Die bekannten Windows-Ordner des angemeldeten Kontos.</summary>
public static class SystemFolderLocator
{
    public static SystemFolders Current() => new(
        ProgramData: Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        ProgramFiles: Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        ProgramFilesX86: Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        LocalAppData: Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        RoamingAppData: Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        UserProfile: Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Desktop: Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        WindowsDirectory: Environment.GetFolderPath(Environment.SpecialFolder.Windows));
}
