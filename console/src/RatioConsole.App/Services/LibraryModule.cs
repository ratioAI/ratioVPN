using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using RatioConsole.App.Pages;
using RatioConsole.App.Shell;
using RatioConsole.App.Theme;
using RatioConsole.App.Windows;
using RatioConsole.Core.Library;
using RatioConsole.Core.Library.Scanners;
using RatioConsole.Core.Settings;

namespace RatioConsole.App.Services;

/// <summary>
/// Steckt Bibliothek, Spielstart und ihre Seiten zusammen. Mit „--demo“ und in der Vorschau bleiben Demo-Bibliothek
/// und Demo-Starter; Bibliotheksseite, Optionen und Dateiauswahl funktionieren trotzdem.
/// </summary>
public static class LibraryModule
{
    /// <summary>Ordner unter den Demo-Daten, in dem die Dateiauswahl in der Demo beginnt; die Vorschau legt dort Dateien an.</summary>
    public const string DemoFolderName = "Demo-Dateien";

    private const string ExecutableExtension = ".exe";
    private static readonly string[] GameExtensions = [ExecutableExtension, ".lnk"];

    public static void Register(ConsoleContext context, bool demo)
    {
        if (!demo) UseRealServices(context);
        context.CreateLibraryPage = () => new LibraryPage(context);
        context.ShowGameOptions = game => context.Navigator.ShowSheet(new GameOptionsSheet(context, game));
        context.ShowAddGame = () => ShowAddGame(context);
    }

    /// <summary>Was das Fenster braucht: Rückkehr nach dem Spiel und der Hinweis bei Adminabfragen.</summary>
    public static void Attach(ConsoleContext context, Window window)
    {
        if (context.Launcher is GameLauncher launcher) launcher.Window = window;
        if (!context.IsDemo) new ConsentWatcher(context.Navigator).Start();
    }

    public static string DemoFolder(AppPaths paths) => Path.Combine(paths.Root, DemoFolderName);

    /// <summary>Startordner der Dateiauswahl; null zeigt die Laufwerke. Die Demo beginnt immer bei den Demo-Dateien.</summary>
    public static string? StartFolder(ConsoleContext context, Environment.SpecialFolder? folder)
    {
        if (context.IsDemo) return DemoFolder(context.Paths);
        if (folder is not { } special) return null;
        var path = Environment.GetFolderPath(special);
        return path.Length > 0 ? path : null;
    }

    /// <summary>Scannt neu und sagt Bescheid, wenn es scheitert; ins Protokoll schreibt der Dienst den Fehler selbst.</summary>
    public static async Task RescanAsync(ConsoleContext context)
    {
        try
        {
            await context.Library.RescanAsync();
        }
        catch (Exception ex)
        {
            // Jeder Fehler eines Scans landet hier, auch ein Programmierfehler; die Konsole soll deshalb nicht abstürzen.
            context.Log.Write($"Bibliothek nach Änderung nicht neu gescannt: {ex.Message}");
            context.Navigator.ShowToast("Scan fehlgeschlagen", Icons.Warning, ToastKind.Error);
        }
    }

    private static void UseRealServices(ConsoleContext context)
    {
        var library = CreateLibrary(context);
        context.Library = library;
        context.CoverPathFor = game => library.CoverPathFor(game.Id);
        context.Launcher = new GameLauncher(context);
        library.Start();
    }

    private static LibraryService CreateLibrary(ConsoleContext context)
    {
        var files = new FileSystemReader();
        var registry = new RegistryReader();
        var folders = SystemFolderLocator.Current();
        var packages = new PackageSource(context.Log);
        var settings = context.Settings.Library;
        ILibraryScanner[] scanners =
        [
            new SteamScanner(files, registry),
            new EpicScanner(files, folders),
            new GogScanner(files, registry),
            new EaAppScanner(files, registry),
            new UbisoftScanner(files, registry),
            new BattleNetScanner(files, registry),
            new RiotScanner(files, folders),
            new XboxScanner(files, packages),
            new MinecraftScanner(files, packages, folders, settings),
            new ExtrasScanner(files, folders, settings),
            new ManualScanner(files, registry, folders, settings),
        ];

        var state = new LibraryStateStore(context.Paths.LibraryFile);
        if (state.LoadProblem is { } problem) context.Log.Write(problem);
        // Lebt so lange wie die Konsole; der Handler hält die Verbindungen zu SteamGridDB offen.
        var steamGridDb = new SteamGridDbClient(new SocketsHttpHandler(), context.Secrets);
        var covers = new CoverResolver(files, registry, context.Paths, steamGridDb, TimeProvider.System, context.Log);
        return new LibraryService(scanners, settings, state, covers, context.Log, TimeProvider.System);
    }

    private static void ShowAddGame(ConsoleContext context)
    {
        context.Navigator.CloseSheet();
        context.Navigator.Navigate(new FilePickerPage(context, "Spiel hinzufügen", GameExtensions, StartFolder(context, null), path =>
        {
            if (path is not null) AddManualGame(context, path);
        }));
    }

    private static void AddManualGame(ConsoleContext context, string path)
    {
        var settings = context.Settings.Library;
        var normalized = WindowsPath.Normalize(path);
        if (settings.ManualGames.Any(game => string.Equals(WindowsPath.Normalize(game.Path), normalized, StringComparison.OrdinalIgnoreCase)))
        {
            context.Navigator.ShowToast("Schon in der Bibliothek", Icons.Info);
            return;
        }

        var added = new ManualGame { Title = ManualGameTitle.From(path, ProductNameOf(path)), Path = path };
        SaveManualGames(context, [.. settings.ManualGames, added]);
        context.Navigator.ShowToast($"„{added.Title}“ hinzugefügt", Icons.Add, ToastKind.Success);
    }

    /// <summary>Nimmt einen eigenen Eintrag aus der Bibliothek; die Datei selbst bleibt, wo sie ist.</summary>
    public static void RemoveManualGame(ConsoleContext context, string gameId)
    {
        var remaining = context.Settings.Library.ManualGames
            .Where(manual => GameEntry.MakeId(GameSource.Manual, manual.Id) != gameId)
            .ToList();
        SaveManualGames(context, remaining);
    }

    /// <summary>Neue Liste statt Ändern: ein laufender Scan liest die alte womöglich gerade im Hintergrund.</summary>
    private static void SaveManualGames(ConsoleContext context, List<ManualGame> games)
    {
        context.Settings.Library.ManualGames = games;
        context.SaveSettings();
        _ = RescanAsync(context);
    }

    private static string? ProductNameOf(string path)
    {
        if (!path.EndsWith(ExecutableExtension, StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            return FileVersionInfo.GetVersionInfo(path).ProductName;
        }
        catch (FileNotFoundException)
        {
            // Inzwischen gelöscht oder das Laufwerk ist weg: dann trägt der Eintrag den Dateinamen.
            return null;
        }
    }
}
