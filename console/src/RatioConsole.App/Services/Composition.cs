using System;
using RatioConsole.App.Overlay;
using RatioConsole.App.Pages;
using RatioConsole.App.Pages.Home;
using RatioConsole.App.Services.Demo;
using RatioConsole.App.Shell;
using RatioConsole.App.Theme;
using RatioConsole.Core.Diagnostics;
using RatioConsole.Core.Settings;

namespace RatioConsole.App.Services;

/// <summary>
/// Setzt die Konsole zusammen: hier wählt jedes Modul seinen echten Dienst oder, mit „--demo“ und in der
/// Vorschau, den Demo-Dienst. Seiten kennen nur die Schnittstellen im <see cref="ConsoleContext"/>.
/// </summary>
public static class Composition
{
    public static ConsoleContext Create(AppPaths paths, ConsoleSettings settings, JsonFileStore<ConsoleSettings> store,
        FileLog log, IPadHub pads, bool demo, bool reduceMotion = false)
    {
        var secretsStore = new JsonFileStore<ConsoleSecrets>(paths.SecretsFile);
        var context = new ConsoleContext
        {
            Paths = paths,
            Settings = settings,
            SettingsStore = store,
            Log = log,
            Secrets = secretsStore.Load(),
            SecretsStore = secretsStore,
            Pads = pads,
            Sounds = new SoundBoard { Enabled = settings.Input.UiSounds && !reduceMotion },
            Library = new DemoLibrary(DateTimeOffset.Now),
            Vpn = new DemoVpn(),
            Launcher = new DemoLauncher(),
            Browser = new DemoBrowser(),
            Keyboard = new DemoKeyboard(),
            IsDemo = demo,
            ReduceMotion = reduceMotion,
        };
        context.CreateSettingsPage = () => new PlaceholderPage(context, "Einstellungen", Icons.Settings);
        return context;
    }

    /// <summary>Verbindet Fenster, Eingabe und Startbildschirm, nachdem das Fenster existiert.</summary>
    public static void Attach(ConsoleContext context, MainWindow window)
    {
        context.Input = new InputRouter(context, window);
        context.HomePressed = () =>
        {
            window.Activate();
            context.Navigator.GoHome();
        };
        context.HomeRows.Add(new LibraryRowSource(context));
        context.HomeRows.Add(new WebRowSource(context));
        context.HomeRows.Add(new SystemRowSource(context));
        AttachKeyboard(context);
        window.Navigate(new HomePage(context));
    }

    /// <summary>Texteingabe über das Blatt; die Tastatur über Spielen nur außerhalb der Demo, weil sie echte Tasten sendet.</summary>
    private static void AttachKeyboard(ConsoleContext context)
    {
        context.PromptText = request => context.Navigator.ShowSheet(new TextPromptSheet(context, request));
        if (!context.IsDemo) context.Keyboard = new KeyboardWindow(context);
    }
}
