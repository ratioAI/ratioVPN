using System;
using RatioConsole.App.Overlay;
using RatioConsole.App.Pages;
using RatioConsole.App.Pages.Home;
using RatioConsole.App.Services.Demo;
using RatioConsole.App.Shell;
using RatioConsole.App.Theme;
using RatioConsole.App.Windows;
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
            Volume = new DemoVolume(),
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
        AttachSystem(context, window);
        context.HomeRows.Add(new LibraryRowSource(context));
        context.HomeRows.Add(new WebRowSource(context));
        context.HomeRows.Add(new SystemRowSource(context));
        window.Navigate(new HomePage(context));
    }

    /// <summary>Overlay, Ein/Aus, Bildschirm aus, Desktop-Modus und Lautstärke; mit Demo ohne Registry, Monitor und Herunterfahren.</summary>
    private static void AttachSystem(ConsoleContext context, MainWindow window)
    {
        if (!context.IsDemo) context.Volume = new SystemVolume(context.Log);
        var blanker = new ScreenBlanker(context, window);
        var actions = new SystemActions(context, blanker);
        var overlay = new HomeOverlay(context, window, actions);
        context.StartDesktopMode = context.IsDemo
            ? () => context.Navigator.ShowToast("Desktop-Modus (Demo)", Icons.Desktop)
            : new DesktopMode(context, window).Start;
        context.ShowPowerMenu = () => context.Navigator.ShowSheet(new PowerSheet(context, actions));
        context.HomePressed = () =>
        {
            // Home weckt einen schwarzen Bildschirm nur auf, statt gleich das Overlay zu öffnen.
            if (blanker.IsBlank) blanker.Wake();
            else overlay.Toggle();
        };
        if (context.IsDemo) return;
        var idle = new IdleService(context, window, blanker);
        idle.Start();
    }
}
