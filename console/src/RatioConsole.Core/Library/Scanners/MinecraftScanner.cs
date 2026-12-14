using RatioConsole.Core.Settings;

namespace RatioConsole.Core.Library.Scanners;

/// <summary>Feste Einträge für Minecraft-Launcher, Bedrock, Lunar Client und Ratio Launcher, jeweils nur wenn installiert.</summary>
public sealed class MinecraftScanner : ILibraryScanner
{
    public const string LauncherFamily = "Microsoft.4297127D64EC6_8wekyb3d8bbwe";
    public const string BedrockFamily = "Microsoft.MinecraftUWP_8wekyb3d8bbwe";
    private const string LauncherAppId = "Minecraft";
    private const string BedrockAppId = "App";
    private const string LauncherTitle = "Minecraft Launcher";

    private readonly IFileSystemReader _files;
    private readonly IPackageSource _packages;
    private readonly SystemFolders _folders;
    private readonly LibrarySettings _settings;

    public MinecraftScanner(IFileSystemReader files, IPackageSource packages, SystemFolders folders, LibrarySettings settings)
    {
        _files = files;
        _packages = packages;
        _folders = folders;
        _settings = settings;
    }

    public GameSource Source => GameSource.Minecraft;

    public static bool IsMinecraftPackage(string familyName) =>
        string.Equals(familyName, LauncherFamily, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(familyName, BedrockFamily, StringComparison.OrdinalIgnoreCase);

    public IEnumerable<GameEntry> Scan(ICollection<ScanProblem> problems)
    {
        var packages = _packages.GetPackages();
        var launcher = FromPackage(packages, LauncherFamily, LauncherAppId, "launcher", LauncherTitle)
            ?? FixedProgram.Find(_files, Source, "launcher", LauncherTitle,
                WindowsPath.Combine(_folders.ProgramFilesX86, "Minecraft Launcher", "MinecraftLauncher.exe"));
        var lunar = FixedProgram.Find(_files, Source, "lunar-client", "Lunar Client",
            WindowsPath.Combine(_folders.LocalAppData, "Programs", "lunarclient", "Lunar Client.exe"));
        GameEntry?[] candidates =
        [
            WithJavaRuntimes(launcher,
                WindowsPath.Combine(_folders.LocalAppData, "Packages", LauncherFamily, "LocalCache", "Local", "runtime"),
                WindowsPath.Combine(_folders.RoamingAppData, ".minecraft", "runtime")),
            FromPackage(packages, BedrockFamily, BedrockAppId, "bedrock", "Minecraft Bedrock"),
            WithJavaRuntimes(lunar, WindowsPath.Combine(_folders.UserProfile, ".lunarclient")),
            FindRatioLauncher(problems),
        ];
        return candidates.OfType<GameEntry>().ToList();
    }

    /// <summary>
    /// Java Edition läuft als javaw.exe aus einer eigenen Laufzeit außerhalb des Launcher-Ordners. Ohne diese Ordner verfolgte
    /// die Sitzung nur den Launcher, der sich nach dem Start meist schließt.
    /// </summary>
    private static GameEntry? WithJavaRuntimes(GameEntry? game, params string[] runtimes) =>
        game is null ? null : game with { TrackedDirectories = runtimes };

    private GameEntry? FromPackage(IReadOnlyList<InstalledPackage> packages, string family, string appId, string key, string title)
    {
        var package = packages.FirstOrDefault(p => string.Equals(p.FamilyName, family, StringComparison.OrdinalIgnoreCase));
        if (package is null) return null;
        return new GameEntry
        {
            Id = GameEntry.MakeId(Source, key),
            Title = title,
            Source = Source,
            Launch = LaunchTarget.ForPackagedApp($"{family}!{appId}"),
            InstallDirectory = WindowsPath.Normalize(package.InstallLocation),
        };
    }

    /// <summary>Der Pfad steht in den Einstellungen; fehlt die Datei dort, soll das im Protokoll auffallen.</summary>
    private GameEntry? FindRatioLauncher(ICollection<ScanProblem> problems)
    {
        var path = ScanInput.Clean(_settings.RatioLauncherPath);
        if (path is null) return null;
        var game = FixedProgram.Find(_files, Source, "ratio-launcher", "Ratio Launcher", path);
        if (game is null) problems.Add(new ScanProblem(Source, $"Ratio Launcher nicht gefunden: {path}"));
        return game;
    }
}
