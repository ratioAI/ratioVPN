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
            IsDemo = demo,
            ReduceMotion = reduceMotion,
        };
        context.CreateSettingsPage = () => new PlaceholderPage(context, "Einstellungen", Icons.Settings);
        LibraryModule.Register(context, demo);
        // Vor dem Fenster, weil die obere Leiste sich beim Erstellen an context.Vpn hängt.
        if (!demo) context.Vpn = BridgeConnection.Start(context);
        return context;
    }

    /// <summary>Verbindet Fenster, Eingabe und Startbildschirm, nachdem das Fenster existiert.</summary>
    public static void Attach(ConsoleContext context, MainWindow window)
    {
        context.Input = new InputRouter(context, window);
        LibraryModule.Attach(context, window);
        context.HomePressed = () =>
        {
            window.Activate();
            context.Navigator.GoHome();
        };
        context.HomeRows.Add(new LibraryRowSource(context));
        context.HomeRows.Add(new WebRowSource(context));
        context.HomeRows.Add(new SystemRowSource(context));
        AttachStreaming(context, window);
        AttachKeyboard(context);
        AttachPhoneKeyboard(context, window);
        // Auch in der Demo: die Seite legt dort kein WebView an und bewegt keinen Zeiger.
        context.Browser = new BrowserService(context);
        window.Navigate(new HomePage(context));
    }

    /// <summary>Streaming-Reihe; die Demo startet kein Edge und fragt keinen Proxy an.</summary>
    private static void AttachStreaming(ConsoleContext context, MainWindow window)
    {
        IStreamingLauncher launcher = context.IsDemo ? new DemoStreamingLauncher(context) : new StreamingLauncher(context, window);
        context.IsStreaming = () => launcher.IsStreaming;
        context.HomeRows.Add(new StreamingRowSource(context, launcher));
    }

    /// <summary>Texteingabe über das Blatt; die Tastatur über Spielen nur außerhalb der Demo, weil sie echte Tasten sendet.</summary>
    private static void AttachKeyboard(ConsoleContext context)
    {
        context.PromptText = request => context.Navigator.ShowSheet(new TextPromptSheet(context, request));
        if (!context.IsDemo) context.Keyboard = new KeyboardWindow(context);
    }

    /// <summary>Handy-Tastatur; in der Demo ohne Server, weil er einen Port im Heimnetz öffnet.</summary>
    private static void AttachPhoneKeyboard(ConsoleContext context, MainWindow window)
    {
        if (context.IsDemo)
        {
            context.SetPhoneKeyboard = on => SavePhoneKeyboardEnabled(context, on);
            context.ShowPhonePairing = () => context.Navigator.ShowSheet(new PhonePairingSheet(context, DemoPhonePairing.Code, DemoPhonePairing.Address));
            return;
        }
        var server = new PhoneKeyboardServer(context, window.Dispatcher);
        server.Paired += () => OnPhonePaired(context);
        context.SetPhoneKeyboard = on =>
        {
            if (on) server.Start();
            else server.Stop();
            SavePhoneKeyboardEnabled(context, server.IsRunning);
        };
        context.ShowPhonePairing = () => ShowPhonePairing(context, server);
        if (context.Settings.System.PhoneKeyboardEnabled) server.Start();
        window.Closed += (_, _) => server.Stop();
    }

    /// <summary>Koppeln heißt, die Handy-Tastatur benutzen zu wollen; deshalb schaltet es sie bei Bedarf ein.</summary>
    private static void ShowPhonePairing(ConsoleContext context, PhoneKeyboardServer server)
    {
        if (!server.IsRunning) context.SetPhoneKeyboard?.Invoke(true);
        if (!server.IsRunning) return;
        if (LanAddress.Find() is not { } address)
        {
            context.Navigator.ShowToast("Kein Heimnetz", Icons.Warning, ToastKind.Warning);
            return;
        }
        string code = server.BeginPairing();
        context.Navigator.ShowSheet(new PhonePairingSheet(context, code, $"http://{address}:{server.Port}/"));
    }

    private static void OnPhonePaired(ConsoleContext context)
    {
        if (context.Navigator.CurrentSheet is PhonePairingSheet) context.Navigator.CloseSheet();
        context.Navigator.ShowToast("Handy gekoppelt", Icons.Phone, ToastKind.Success);
    }

    private static void SavePhoneKeyboardEnabled(ConsoleContext context, bool on)
    {
        if (context.Settings.System.PhoneKeyboardEnabled == on) return;
        context.Settings.System.PhoneKeyboardEnabled = on;
        context.SaveSettings();
    }
}
