using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows.Threading;
using RatioConsole.App.Services;
using RatioConsole.Core.Diagnostics;
using RatioConsole.Core.Input;
using RatioConsole.Core.Settings;
using SDL;

namespace RatioConsole.App.Input;

/// <summary>
/// Liest Controller über SDL3 auf einem eigenen Thread, auch wenn ein Spiel im Vordergrund läuft.
/// Switch Pro und Joy-Cons spricht SDL direkt per HIDAPI an; zwei Joy-Cons legt es auf Wunsch zusammen.
/// Ereignisse gehen auf den UI-Thread.
/// </summary>
public sealed unsafe class ControllerService : IPadHub, IDisposable
{
    private const int TickMs = 8;
    private const long BatteryPollMs = 30_000;
    private const double TriggerThreshold = 0.5;
    private const int MaxPlayers = 8;

    private readonly Dispatcher _dispatcher;
    private readonly FileLog _log;
    private readonly InputSettings _settings;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly object _stickLock = new();
    private readonly Dictionary<SDL_JoystickID, Pad> _pads = new();
    private Thread? _thread;
    private volatile bool _running;
    private volatile bool _restartRequested;
    private IReadOnlyList<PadInfo> _padInfos = [];
    private StickState _sticks = StickState.Centered;
    private long _lastBatteryPoll;

    public ControllerService(Dispatcher dispatcher, FileLog log, InputSettings settings)
    {
        _dispatcher = dispatcher;
        _log = log;
        _settings = settings;
    }

    public IReadOnlyList<PadInfo> Pads => _padInfos;
    public PadFamily PrimaryFamily { get; private set; } = PadFamily.Nintendo;

    public event Action? PadsChanged;
    public event Action<int, UiAction, bool>? ActionPressed;
    public event Action<int, PadButton, bool>? ButtonChanged;

    public StickState ReadSticks()
    {
        lock (_stickLock) return _sticks;
    }

    public void Start()
    {
        _running = true;
        _thread = new Thread(Run) { IsBackground = true, Name = "SDL-Controller" };
        _thread.Start();
    }

    /// <summary>Startet SDL neu, z. B. nach dem Umschalten „Joy-Cons zusammen/getrennt“.</summary>
    public void Restart() => _restartRequested = true;

    public void Dispose()
    {
        _running = false;
        _thread?.Join(TimeSpan.FromSeconds(1));
    }

    private void Run()
    {
        try
        {
            while (_running)
            {
                if (!InitSdl()) return;
                _restartRequested = false;
                while (_running && !_restartRequested)
                {
                    PollEvents();
                    TickRepeaters();
                    PollBatteries();
                    PublishSticks();
                    Thread.Sleep(TickMs);
                }
                CloseAll();
                SDL3.SDL_Quit();
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _log.Write($"Controller-Unterstützung fehlt ({ex.Message}). Bedienung nur mit Tastatur und Maus.");
        }
    }

    private bool InitSdl()
    {
        SDL3.SDL_SetHint(SDL3.SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS, "1");
        SDL3.SDL_SetHint(SDL3.SDL_HINT_JOYSTICK_HIDAPI_SWITCH, "1");
        SDL3.SDL_SetHint(SDL3.SDL_HINT_JOYSTICK_HIDAPI_JOY_CONS, "1");
        SDL3.SDL_SetHint(SDL3.SDL_HINT_JOYSTICK_HIDAPI_SWITCH2, "1");
        SDL3.SDL_SetHint(SDL3.SDL_HINT_JOYSTICK_HIDAPI_SWITCH_PLAYER_LED, "1");
        SDL3.SDL_SetHint(SDL3.SDL_HINT_JOYSTICK_HIDAPI_COMBINE_JOY_CONS, _settings.JoyCons == JoyConMode.Combined ? "1" : "0");
        if (SDL3.SDL_Init(SDL_InitFlags.SDL_INIT_GAMEPAD)) return true;
        _log.Write($"SDL konnte nicht starten: {SDL3.SDL_GetError()}");
        return false;
    }

    private void PollEvents()
    {
        SDL_Event ev;
        while (SDL3.SDL_PollEvent(&ev))
        {
            switch (ev.Type)
            {
                case SDL_EventType.SDL_EVENT_GAMEPAD_ADDED:
                    OpenPad(ev.gdevice.which);
                    break;
                case SDL_EventType.SDL_EVENT_GAMEPAD_REMOVED:
                    ClosePad(ev.gdevice.which);
                    break;
                case SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_DOWN:
                case SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_UP:
                    if (_pads.TryGetValue(ev.gbutton.which, out var pad) && ToPadButton(ev.gbutton.Button) is { } button)
                        OnButton(pad, button, ev.gbutton.down);
                    break;
                case SDL_EventType.SDL_EVENT_GAMEPAD_AXIS_MOTION:
                    if (_pads.TryGetValue(ev.gaxis.which, out var axisPad)) OnAxis(axisPad, ev.gaxis.Axis, ev.gaxis.value);
                    break;
            }
        }
    }

    private void OpenPad(SDL_JoystickID id)
    {
        if (_pads.ContainsKey(id)) return;
        var handle = SDL3.SDL_OpenGamepad(id);
        if (handle == null)
        {
            _log.Write($"Controller ließ sich nicht öffnen: {SDL3.SDL_GetError()}");
            return;
        }
        int player = Enumerable.Range(1, MaxPlayers).FirstOrDefault(n => _pads.Values.All(p => p.Player != n), MaxPlayers);
        var pad = new Pad(handle, player, SDL3.SDL_GetGamepadName(handle) ?? "Controller", FamilyOf(SDL3.SDL_GetGamepadType(handle)));
        _pads[id] = pad;
        ReadBattery(pad);
        PublishPads();
    }

    private void ClosePad(SDL_JoystickID id)
    {
        if (!_pads.Remove(id, out var pad)) return;
        pad.Repeater.ReleaseAll();
        SDL3.SDL_CloseGamepad(pad.Handle);
        PublishPads();
    }

    private void CloseAll()
    {
        foreach (var id in _pads.Keys.ToList()) ClosePad(id);
    }

    private void OnButton(Pad pad, PadButton button, bool down)
    {
        PrimaryFamily = pad.Family;
        int player = pad.Player;
        Post(() => ButtonChanged?.Invoke(player, button, down));
        if (ButtonMap.ToAction(button, _settings.Layout) is not { } action) return;
        if (action.IsDirection())
        {
            if (down) Emit(pad, pad.Repeater.Press(action, _clock.ElapsedMilliseconds), repeat: false);
            else pad.Repeater.Release(action);
            return;
        }
        if (down) Emit(pad, action, repeat: false);
    }

    private void OnAxis(Pad pad, SDL_GamepadAxis axis, short raw)
    {
        double value = raw / 32767.0;
        switch (axis)
        {
            case SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTX: pad.LeftX = value; UpdateStickDirection(pad); break;
            case SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTY: pad.LeftY = value; UpdateStickDirection(pad); break;
            case SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTX: pad.RightX = value; break;
            case SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTY: pad.RightY = value; break;
            case SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFT_TRIGGER: UpdateTrigger(pad, PadButton.ZL, value, ref pad.LeftTriggerDown); break;
            case SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHT_TRIGGER: UpdateTrigger(pad, PadButton.ZR, value, ref pad.RightTriggerDown); break;
        }
    }

    /// <summary>ZL/ZR sind bei Switch-Controllern digital, SDL meldet sie aber als Achse.</summary>
    private void UpdateTrigger(Pad pad, PadButton button, double value, ref bool isDown)
    {
        bool down = value >= TriggerThreshold;
        if (down == isDown) return;
        isDown = down;
        OnButton(pad, button, down);
    }

    private void UpdateStickDirection(Pad pad)
    {
        var direction = StickDirection.From(pad.LeftX, pad.LeftY, pad.StickDirection);
        if (direction == pad.StickDirection) return;
        if (pad.StickDirection is { } old) pad.Repeater.Release(old);
        pad.StickDirection = direction;
        if (direction is { } pressed) Emit(pad, pad.Repeater.Press(pressed, _clock.ElapsedMilliseconds), repeat: false);
    }

    private void TickRepeaters()
    {
        long now = _clock.ElapsedMilliseconds;
        foreach (var pad in _pads.Values)
        {
            if (pad.Repeater.Tick(now) is { } repeated) Emit(pad, repeated, repeat: true);
        }
    }

    private void PollBatteries()
    {
        long now = _clock.ElapsedMilliseconds;
        if (now - _lastBatteryPoll < BatteryPollMs) return;
        _lastBatteryPoll = now;
        bool changed = false;
        foreach (var pad in _pads.Values) changed |= ReadBattery(pad);
        if (changed) PublishPads();
    }

    private static bool ReadBattery(Pad pad)
    {
        int percent;
        var state = SDL3.SDL_GetGamepadPowerInfo(pad.Handle, &percent);
        bool hasBattery = state is SDL_PowerState.SDL_POWERSTATE_ON_BATTERY or SDL_PowerState.SDL_POWERSTATE_CHARGING or SDL_PowerState.SDL_POWERSTATE_CHARGED;
        int? battery = hasBattery && percent >= 0 ? percent : null;
        bool charging = state is SDL_PowerState.SDL_POWERSTATE_CHARGING;
        if (battery == pad.Battery && charging == pad.Charging) return false;
        pad.Battery = battery;
        pad.Charging = charging;
        return true;
    }

    private void PublishSticks()
    {
        var combined = StickState.Centered;
        foreach (var pad in _pads.Values)
        {
            combined = new StickState(
                Stronger(combined.LeftX, pad.LeftX), Stronger(combined.LeftY, pad.LeftY),
                Stronger(combined.RightX, pad.RightX), Stronger(combined.RightY, pad.RightY));
        }
        lock (_stickLock) _sticks = combined;
    }

    private static double Stronger(double a, double b) => Math.Abs(b) > Math.Abs(a) ? b : a;

    private void PublishPads()
    {
        var infos = _pads.Values.OrderBy(p => p.Player)
            .Select(p => new PadInfo(p.Player, p.Name, p.Family, p.Battery, p.Charging))
            .ToList();
        Post(() =>
        {
            _padInfos = infos;
            PadsChanged?.Invoke();
        });
    }

    private void Emit(Pad pad, UiAction action, bool repeat)
    {
        int player = pad.Player;
        Post(() => ActionPressed?.Invoke(player, action, repeat));
    }

    private void Post(Action action) => _dispatcher.BeginInvoke(action);

    private static PadButton? ToPadButton(SDL_GamepadButton button) => button switch
    {
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH => PadButton.South,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_EAST => PadButton.East,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_WEST => PadButton.West,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_NORTH => PadButton.North,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_BACK => PadButton.Minus,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START => PadButton.Plus,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_GUIDE => PadButton.Home,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_MISC1 => PadButton.Capture,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_STICK => PadButton.LeftStick,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_STICK => PadButton.RightStick,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_SHOULDER => PadButton.L,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_SHOULDER => PadButton.R,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_UP => PadButton.DPadUp,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_DOWN => PadButton.DPadDown,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_LEFT => PadButton.DPadLeft,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_RIGHT => PadButton.DPadRight,
        _ => null,
    };

    private static PadFamily FamilyOf(SDL_GamepadType type) => type switch
    {
        SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_PRO
            or SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_LEFT
            or SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_RIGHT
            or SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_PAIR => PadFamily.Nintendo,
        SDL_GamepadType.SDL_GAMEPAD_TYPE_XBOX360 or SDL_GamepadType.SDL_GAMEPAD_TYPE_XBOXONE => PadFamily.Xbox,
        SDL_GamepadType.SDL_GAMEPAD_TYPE_PS3 or SDL_GamepadType.SDL_GAMEPAD_TYPE_PS4 or SDL_GamepadType.SDL_GAMEPAD_TYPE_PS5 => PadFamily.PlayStation,
        _ => PadFamily.Other,
    };

    private sealed class Pad(SDL_Gamepad* handle, int player, string name, PadFamily family)
    {
        public SDL_Gamepad* Handle { get; } = handle;
        public int Player { get; } = player;
        public string Name { get; } = name;
        public PadFamily Family { get; } = family;
        public DirectionRepeater Repeater { get; } = new();
        public UiAction? StickDirection;
        public double LeftX, LeftY, RightX, RightY;
        public bool LeftTriggerDown, RightTriggerDown;
        public int? Battery;
        public bool Charging;
    }
}
