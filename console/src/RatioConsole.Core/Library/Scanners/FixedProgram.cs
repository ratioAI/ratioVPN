namespace RatioConsole.Core.Library.Scanners;

/// <summary>Programme an festen Orten (Minecraft-Launcher, Moonlight, mpv …), die nur erscheinen, wenn die exe da ist.</summary>
internal static class FixedProgram
{
    public static GameEntry? Find(IFileSystemReader files, GameSource source, string key, string title, string exePath,
        IReadOnlyList<string>? arguments = null)
    {
        var path = WindowsPath.Normalize(exePath);
        if (!files.FileExists(path)) return null;
        var folder = WindowsPath.GetDirectoryName(path);
        return new GameEntry
        {
            Id = GameEntry.MakeId(source, key),
            Title = title,
            Source = source,
            Launch = LaunchTarget.ForExecutable(path, arguments, folder),
            InstallDirectory = folder,
        };
    }
}
