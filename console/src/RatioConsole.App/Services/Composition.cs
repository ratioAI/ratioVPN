using System;
using System.Threading.Tasks;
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
    private static readonly TimeSpan UpdateCheckDelay = TimeSpan.FromSeconds(30);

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
            Updates = new DemoUpdates(),
            IsDemo = demo,
            ReduceMotion = reduceMotion,
        };
        var settingsServices = demo ? DemoSettingsServices.Create() : CreateSettingsServices(log);
        context.CreateSettingsPage = () => new SettingsPage(context, settingsServices);
        LibraryModule.Register(context, demo);
        // Vor dem Fenster, weil die obere Leiste sich beim Erstellen an context.Vpn hängt.
        if (!demo) context.Vpn = BridgeConnection.Start(context);
        return context;
    }

    /// <summary>Echte Geräte für die Einstellungen; angefasst werden sie erst, wenn die Seite sie braucht.</summary>
    private static SettingsServices CreateSettingsServices(FileLog log) =>
        new(new AudioDevices(log), new EqualizerApo(log), new DisplayModes(log), new BluetoothPairing(log), new WifiNetworks(log));

    /// <summary>Verbindet Fenster, Eingabe und Startbildschirm, nachdem das Fenster existiert.</summary>
    public static void Attach(ConsoleContext context, MainWindow window)
    {
        context.Input = new InputRouter(context, window);
        LibraryModule.Attach(context, window);
        AttachSystem(context, window);
        AttachUpdates(context);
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
        context.StopStreaming = launcher.StopAsync;
        var streamingRow = new StreamingRowSource(context, launcher);
        context.HomeRows.Add(streamingRow);
        context.ShowHiddenStreamingTiles = () =>
        {
            context.Settings.Streaming.HiddenTiles = [];
            context.SaveSettings();
            streamingRow.Refresh();
        };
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
        context.Navigator.ShowSheet(new PhonePairingSheet(context, code, $"http://{address}:{server.Port}/", server.EndPairing));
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

    /// <summary>Echte Update-Prüfung ohne Demo; beim Start nur, wenn sie eingeschaltet ist, und gemeldet wird nur eine neue Version.</summary>
    private static void AttachUpdates(ConsoleContext context)
    {
        if (context.IsDemo) return;
        context.Updates = new UpdateService(context.Paths, context.Settings.System, context.Log);
        if (context.Settings.System.CheckForUpdates) _ = AnnounceUpdateAsync(context);
    }

    private static async Task AnnounceUpdateAsync(ConsoleContext context)
    {
        // Direkt nach der Anmeldung ist das Netz oft noch nicht da, und der Startbildschirm soll zuerst kommen.
        await Task.Delay(UpdateCheckDelay);
        await context.Updates.CheckAsync();
        if (context.Updates.State != UpdateState.Available) return;
        context.Navigator.ShowToast($"Update {context.Updates.AvailableVersion} verfügbar", Icons.Download);
    }
}
