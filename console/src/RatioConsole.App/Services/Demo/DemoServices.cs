using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RatioConsole.App.Theme;
using RatioConsole.Core.Input;
using RatioConsole.Core.Library;
using RatioConsole.Core.Streaming;
using RatioConsole.Core.Vpn;

namespace RatioConsole.App.Services.Demo;

/// <summary>Erfundene Spiele für Vorschau und „--demo“; keine echten Titel, keine echten Cover.</summary>
public sealed class DemoLibrary : ILibrary
{
    private readonly Dictionary<string, GameUserData> _data = new();

    public DemoLibrary(DateTimeOffset now)
    {
        var titles = new (string Title, GameSource Source, int Hours, int DaysAgo, bool Favorite)[]
        {
            ("Nebelküste", GameSource.Steam, 42, 1, true),
            ("Orbit Drift", GameSource.Epic, 17, 0, false),
            ("Kartenhaus", GameSource.Steam, 8, 3, false),
            ("Tiefsee Zwei", GameSource.Gog, 63, 6, true),
            ("Glutkern", GameSource.BattleNet, 120, 12, false),
            ("Pixelpost", GameSource.Xbox, 2, 20, false),
            ("Sternwarte", GameSource.Steam, 0, -1, false),
            ("Rostlicht", GameSource.EaApp, 5, 40, false),
            ("Funkstille", GameSource.Ubisoft, 11, 90, false),
            ("Blockwerk", GameSource.Minecraft, 210, 2, true),
            ("Kometenjagd", GameSource.Riot, 33, 15, false),
            ("Schlier Party", GameSource.Manual, 4, 30, false),
        };
        Games = titles.Select(t => new GameEntry
        {
            Id = GameEntry.MakeId(t.Source, t.Title.Replace(' ', '-')),
            Title = t.Title,
            Source = t.Source,
            Launch = LaunchTarget.ForUri("about:blank"),
        }).ToList();
        for (int i = 0; i < titles.Length; i++)
        {
            var t = titles[i];
            _data[Games[i].Id] = new GameUserData
            {
                Favorite = t.Favorite,
                Party = t.Title == "Schlier Party" || t.Title == "Blockwerk",
                PlaySeconds = t.Hours * 3600L,
                LastPlayed = t.DaysAgo < 0 ? null : now.AddDays(-t.DaysAgo).AddHours(-i),
            };
        }
    }

    private DemoLibrary(IReadOnlyList<GameEntry> games) => Games = games;

    /// <summary>Bibliothek ohne Spiele, für das Vorschaubild der leeren Bibliothek.</summary>
    public static DemoLibrary CreateEmpty() => new([]);

    public IReadOnlyList<GameEntry> Games { get; }

    public event Action? Changed;

    public GameUserData DataFor(string gameId) => _data.TryGetValue(gameId, out var data) ? data : new GameUserData();

    public void Update(string gameId, Action<GameUserData> change)
    {
        if (!_data.TryGetValue(gameId, out var data)) _data[gameId] = data = new GameUserData();
        change(data);
        Changed?.Invoke();
    }

    public Task RescanAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}

/// <summary>VPN für Vorschau und „--demo“: immer verbunden, bis eine Szene etwas anderes simuliert. Öffnet keine Pipe.</summary>
public sealed class DemoVpn : IVpnBridge
{
    public VpnSnapshot Current { get; private set; } = new(VpnState.Connected, "DE", "185.107.56.12", "wg-DE-275");

    public event Action? Changed;
    public event Action<VpnSignal>? Signal;

    public IReadOnlyList<VpnConnection> Connections { get; } =
    [
        new("1", "wg-DE-275", "DE", "connected", "185.107.56.12"),
        new("2", "wg-NL-12", "NL", "connected", "146.70.25.4"),
        new("3", "wg-CH-8", "CH", "off", null),
    ];

    public bool KillSwitch { get; private set; } = true;

    public Task<ProxyLease> AssignAsync(string country, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ProxyLease(51234, country, "wg-DE-275", "185.107.56.12"));

    public Task ReleaseAsync(int port, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task ConnectAsync(string country, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task SetKillSwitchAsync(bool on, CancellationToken cancellationToken = default)
    {
        KillSwitch = on;
        Changed?.Invoke();
        return Task.CompletedTask;
    }

    public Task SelectCountryAsync(string country, CancellationToken cancellationToken = default)
    {
        Simulate(Current with { Country = country });
        return Task.CompletedTask;
    }

    /// <summary>Für Vorschaubilder der Sperre.</summary>
    public void Simulate(VpnSnapshot snapshot)
    {
        Current = snapshot;
        Changed?.Invoke();
        Signal?.Invoke(VpnSignal.ForStatus(snapshot, DateTimeOffset.UtcNow));
    }
}

public sealed class DemoLauncher : IGameLauncher
{
    public GameEntry? RunningGame { get; private set; }
    public DateTimeOffset? RunningSince { get; private set; }

    public event Action? RunningGameChanged;

    public Task LaunchAsync(GameEntry game)
    {
        RunningGame = game;
        RunningSince = DateTimeOffset.Now;
        RunningGameChanged?.Invoke();
        return Task.CompletedTask;
    }

    /// <summary>Für Vorschaubilder des Overlays: ein Spiel, das schon eine Weile läuft.</summary>
    public void Simulate(GameEntry game, DateTimeOffset since)
    {
        RunningGame = game;
        RunningSince = since;
        RunningGameChanged?.Invoke();
    }

    public Task<bool> ResumeRunningGameAsync() => Task.FromResult(RunningGame is not null);

    public Task StopRunningGameAsync()
    {
        RunningGame = null;
        RunningSince = null;
        RunningGameChanged?.Invoke();
        return Task.CompletedTask;
    }
}

public sealed class DemoBrowser : IBrowserService
{
    public string? LastUrl { get; private set; }

    public void Open(string? url = null, BrowserMode mode = BrowserMode.Normal) => LastUrl = url;
}

/// <summary>Streaming für Vorschau und „--demo“: startet kein Edge; YouTube öffnet den Browser, der in der Demo nichts lädt.</summary>
public sealed class DemoStreamingLauncher : IStreamingLauncher
{
    private readonly ConsoleContext _context;

    public DemoStreamingLauncher(ConsoleContext context) => _context = context;

    public bool IsStreaming => false;

    public Task LaunchAsync(StreamingTile tile)
    {
        if (tile.Launch == StreamingLaunch.BrowserTv) _context.Browser.Open(tile.Url, BrowserMode.Tv);
        else _context.Navigator.ShowToast($"Demo: {tile.Title} in Edge", Icons.Movie);
        return Task.CompletedTask;
    }

    public Task StopAsync() => Task.CompletedTask;
}

public sealed class DemoKeyboard : IKeyboardService
{
    public bool IsSystemKeyboardOpen { get; private set; }
    public void ShowSystemKeyboard() => IsSystemKeyboardOpen = true;
    public void HideSystemKeyboard() => IsSystemKeyboardOpen = false;
}

/// <summary>Feste Kopplungsdaten für Vorschau und Demo; die Demo öffnet keinen Port.</summary>
public static class DemoPhonePairing
{
    public const string Code = "482913";
    public const string Address = "http://192.168.178.20:47800/";
}

public sealed class DemoPads : IPadHub
{
    public IReadOnlyList<PadInfo> Pads { get; } =
    [
        new(1, "Pro Controller", PadFamily.Nintendo, 80, false),
        new(2, "Joy-Con (L/R)", PadFamily.Nintendo, 35, false),
    ];

    public PadFamily PrimaryFamily => PadFamily.Nintendo;

#pragma warning disable CS0067 // Demo-Controller lösen nie etwas aus.
    public event Action? PadsChanged;
    public event Action<int, UiAction, bool>? ActionPressed;
    public event Action<int, PadButton, bool>? ButtonChanged;
#pragma warning restore CS0067

    public StickState ReadSticks() => StickState.Centered;
}
