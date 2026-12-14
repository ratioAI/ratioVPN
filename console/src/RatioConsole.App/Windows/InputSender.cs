using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace RatioConsole.App.Windows;

/// <summary>
/// Simulierte Tastatur- und Mauseingaben über SendInput: Text als Unicode (unabhängig vom Tastaturlayout),
/// Tastenkürzel, Mausklicks, Mausrad und Zeigerposition. Erreicht nur Fenster ohne höhere Rechte (nicht UAC).
/// </summary>
public static class InputSender
{
    public const ushort VK_BACK = 0x08;
    public const ushort VK_TAB = 0x09;
    public const ushort VK_RETURN = 0x0D;
    public const ushort VK_ESCAPE = 0x1B;
    public const ushort VK_LEFT = 0x25;
    public const ushort VK_UP = 0x26;
    public const ushort VK_RIGHT = 0x27;
    public const ushort VK_DOWN = 0x28;
    public const ushort VK_SNAPSHOT = 0x2C;
    public const ushort VK_LWIN = 0x5B;
    public const ushort VK_MENU = 0x12;
    public const ushort VK_G = 0x47;
    public const ushort VK_MEDIA_NEXT_TRACK = 0xB0;
    public const ushort VK_MEDIA_PREV_TRACK = 0xB1;
    public const ushort VK_MEDIA_PLAY_PAUSE = 0xB3;
    /// <summary>Eine Raste am Mausrad.</summary>
    public const int WheelDelta = 120;

    private const uint INPUT_MOUSE = 0;
    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_UNICODE = 0x0004;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const uint MOUSEEVENTF_WHEEL = 0x0800;
    private const uint MOUSEEVENTF_MOVE = 0x0001;
    /// <summary>Kennung („RCON“) in dwExtraInfo, an der die Konsole ihre eigenen simulierten Tasten wiedererkennt.</summary>
    private static readonly IntPtr OwnInputTag = new(0x52434F4E);

    public static void TypeText(string text)
    {
        var inputs = new List<INPUT>(text.Length * 2);
        foreach (char c in text)
        {
            inputs.Add(Key(0, c, KEYEVENTF_UNICODE));
            inputs.Add(Key(0, c, KEYEVENTF_UNICODE | KEYEVENTF_KEYUP));
        }
        Send(inputs);
    }

    public static void PressKey(ushort virtualKey) => PressChord(virtualKey);

    /// <summary>Drückt alle Tasten der Reihe nach und lässt sie rückwärts los, z. B. Win+Alt+Druck.</summary>
    public static void PressChord(params ushort[] virtualKeys)
    {
        var inputs = new List<INPUT>(virtualKeys.Length * 2);
        foreach (var key in virtualKeys) inputs.Add(Key(key, 0, ExtendedFlag(key)));
        for (int i = virtualKeys.Length - 1; i >= 0; i--) inputs.Add(Key(virtualKeys[i], 0, ExtendedFlag(virtualKeys[i]) | KEYEVENTF_KEYUP));
        Send(inputs);
    }

    public static void LeftClick() => Send([Mouse(MOUSEEVENTF_LEFTDOWN, 0), Mouse(MOUSEEVENTF_LEFTUP, 0)]);

    public static void RightClick() => Send([Mouse(MOUSEEVENTF_RIGHTDOWN, 0), Mouse(MOUSEEVENTF_RIGHTUP, 0)]);

    /// <summary>Positiv scrollt nach oben, wie beim echten Mausrad.</summary>
    public static void Wheel(int delta) => Send([Mouse(MOUSEEVENTF_WHEEL, delta)]);

    /// <summary>Kleine Bewegung, die einen schlafenden Bildschirm weckt, ohne den Zeiger sichtbar zu verschieben.</summary>
    public static void NudgeMouse() => Send([Mouse(MOUSEEVENTF_MOVE, 0, dx: 1), Mouse(MOUSEEVENTF_MOVE, 0, dx: -1)]);

    public static (int X, int Y) GetCursor()
    {
        GetCursorPos(out var point);
        return (point.X, point.Y);
    }

    public static void SetCursor(int x, int y) => SetCursorPos(x, y);

    /// <summary>
    /// Die gerade verarbeitete Tastennachricht kam von hier. Solche Tasten sind Text für ein anderes Fenster; landen sie
    /// mangels Textfeld in der Konsole, dürfen sie dort nichts auslösen.
    /// </summary>
    public static bool IsOwnInput() => GetMessageExtraInfo() == OwnInputTag;

    private static uint ExtendedFlag(ushort key) =>
        key is VK_LEFT or VK_RIGHT or VK_UP or VK_DOWN or VK_LWIN or VK_SNAPSHOT ? KEYEVENTF_EXTENDEDKEY : 0;

    private static void Send(IReadOnlyList<INPUT> inputs)
    {
        if (inputs.Count == 0) return;
        var array = new INPUT[inputs.Count];
        for (int i = 0; i < array.Length; i++) array[i] = inputs[i];
        SendInput((uint)array.Length, array, Marshal.SizeOf<INPUT>());
    }

    private static INPUT Key(ushort virtualKey, ushort scan, uint flags) => new()
    {
        Type = INPUT_KEYBOARD,
        Data = new InputUnion { Keyboard = new KEYBDINPUT { Vk = virtualKey, Scan = scan, Flags = flags, ExtraInfo = OwnInputTag } },
    };

    private static INPUT Mouse(uint flags, int data, int dx = 0) => new()
    {
        Type = INPUT_MOUSE,
        Data = new InputUnion { Mouse = new MOUSEINPUT { Dx = dx, MouseData = data, Flags = flags } },
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint Type;
        public InputUnion Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT Mouse;
        [FieldOffset(0)] public KEYBDINPUT Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int Dx;
        public int Dy;
        public int MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort Vk;
        public ushort Scan;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern IntPtr GetMessageExtraInfo();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetCursorPos(int x, int y);
}

/// <summary>Schickt Text an das Fenster im Vordergrund (Spiele, Launcher).</summary>
public sealed class ForegroundTextTarget : Services.ITextTarget
{
    public void InsertText(string text) => InputSender.TypeText(text);

    public void SendKey(Core.Input.TextKey key) => InputSender.PressKey(key switch
    {
        Core.Input.TextKey.Backspace => InputSender.VK_BACK,
        Core.Input.TextKey.Enter => InputSender.VK_RETURN,
        Core.Input.TextKey.Left => InputSender.VK_LEFT,
        Core.Input.TextKey.Right => InputSender.VK_RIGHT,
        _ => InputSender.VK_TAB,
    });
}
