using System;

namespace RatioConsole.App.Theme;

/// <summary>Zeichen aus Segoe Fluent Icons (Windows 11), die gleichen Codes gibt es in Segoe MDL2 Assets.</summary>
public static class Icons
{
    public const string Home = "\uE80F";
    public const string Settings = "\uE713";
    public const string Power = "\uE7E8";
    public const string Shield = "\uEA18";
    public const string Search = "\uE721";
    public const string Globe = "\uE774";
    public const string Play = "\uE768";
    public const string Pause = "\uE769";
    public const string Next = "\uE893";
    public const string Previous = "\uE892";
    public const string Volume = "\uE767";
    public const string Mute = "\uE74F";
    public const string Keyboard = "\uE765";
    public const string KeyBackspace = "\uE750";
    public const string KeyEnter = "\uE751";
    public const string KeyShift = "\uE752";
    public const string Camera = "\uE722";
    public const string Record = "\uE7C8";
    public const string Gamepad = "\uE7FC";
    public const string Star = "\uE735";
    public const string StarOutline = "\uE734";
    public const string People = "\uE716";
    public const string Library = "\uE8F1";
    public const string Back = "\uE72B";
    public const string Forward = "\uE72A";
    public const string Refresh = "\uE72C";
    public const string Lock = "\uE72E";
    public const string Wifi = "\uE701";
    public const string Bluetooth = "\uE702";
    public const string Display = "\uE7F4";
    public const string Speaker = "\uE7F5";
    public const string Add = "\uE710";
    public const string Folder = "\uE8B7";
    public const string Drive = "\uEDA2";
    public const string Delete = "\uE74D";
    public const string App = "\uE8A5";
    public const string Download = "\uE896";
    public const string Info = "\uE946";
    public const string Phone = "\uE8EA";
    public const string ChevronRight = "\uE76C";
    public const string ChevronLeft = "\uE76B";
    public const string Check = "\uE73E";
    public const string Close = "\uE711";
    public const string Hide = "\uED1A";
    public const string Picture = "\uE8B9";
    public const string Moon = "\uE708";
    public const string Restart = "\uE777";
    public const string Desktop = "\uE8A7";
    public const string Movie = "\uE8B2";
    public const string Music = "\uE8D6";
    public const string Clock = "\uE823";
    public const string Tabs = "\uE737";
    public const string Warning = "\uE7BA";
    public const string Stream = "\uE7F4";

    /// <summary>Akkusymbol in elf Stufen (0–100 %), geladen oder nicht.</summary>
    public static string Battery(int percent, bool charging)
    {
        int step = Math.Clamp((int)Math.Round(percent / 10.0), 0, 10);
        return ((char)((charging ? 0xEBAB : 0xEBA0) + step)).ToString();
    }
}
