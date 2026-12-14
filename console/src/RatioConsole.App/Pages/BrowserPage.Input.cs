using System;
using RatioConsole.App.Services;
using RatioConsole.App.Windows;
using RatioConsole.Core.Browser;
using RatioConsole.Core.Input;

namespace RatioConsole.App.Pages;

/// <summary>Controller-Eingaben im Browser und die Bildschirmtastatur für Adresse und Seitenfelder.</summary>
public sealed partial class BrowserPage
{
    private bool HandleTabAction(UiAction action)
    {
        switch (action)
        {
            case UiAction.Search:
                OpenAddressEntry();
                return true;
            case UiAction.Menu:
                ShowTabList();
                return true;
            case UiAction.Info:
                OpenNewTab();
                return true;
            case UiAction.PageLeft:
                return GoBack();
            case UiAction.PageRight:
                return GoForward();
            default:
                return false;
        }
    }

    private bool HandleWebAction(UiAction action)
    {
        if (action.IsDirection()) return !IsFromStick(action) && PressPageKey(ToPageKey(action));
        switch (action)
        {
            case UiAction.Confirm or UiAction.TriggerRight:
                return Click(isRight: false);
            case UiAction.TriggerLeft:
                return Click(isRight: true);
            case UiAction.Options:
                OpenPageKeyboard();
                return true;
            case UiAction.Back:
                return Leave();
            default:
                return false;
        }
    }

    private bool HandleTvAction(UiAction action)
    {
        if (action.IsDirection()) return PressPageKey(ToPageKey(action));
        switch (action)
        {
            case UiAction.Confirm:
                return PressPageKey(PageKey.Enter);
            case UiAction.Back when Now - _lastTvBackAt <= TvLeaveWindow:
                return Leave();
            case UiAction.Back:
                _lastTvBackAt = Now;
                return PressPageKey(PageKey.Escape);
            case UiAction.Options:
                OpenPageKeyboard();
                return true;
            default:
                return false;
        }
    }

    private void OnPadButton(int _, PadButton button, bool isDown)
    {
        UiAction? direction = button switch
        {
            PadButton.DPadUp => UiAction.Up,
            PadButton.DPadDown => UiAction.Down,
            PadButton.DPadLeft => UiAction.Left,
            PadButton.DPadRight => UiAction.Right,
            _ => null,
        };
        if (direction is not { } held) return;
        if (isDown) _heldDirections.Add(held);
        else _heldDirections.Remove(held);
    }

    /// <summary>
    /// Der linke Stick bewegt den Zeiger und meldet dieselben Richtungen wie das Steuerkreuz. Pfeiltaste wird eine
    /// Richtung deshalb nur bei gedrücktem Steuerkreuz oder bei ruhendem Stick (Tastatur).
    /// </summary>
    private bool IsFromStick(UiAction direction)
    {
        if (_heldDirections.Contains(direction)) return false;
        var sticks = Context.Pads.ReadSticks();
        return Math.Max(Math.Abs(sticks.LeftX), Math.Abs(sticks.LeftY)) >= StickDirection.ReleaseThreshold;
    }

    private static PageKey ToPageKey(UiAction direction) => direction switch
    {
        UiAction.Up => PageKey.Up,
        UiAction.Down => PageKey.Down,
        UiAction.Left => PageKey.Left,
        _ => PageKey.Right,
    };

    private bool PressPageKey(PageKey key)
    {
        if (_deck?.TextTargetFor(_tabs.Active.Id) is not { } page) return false;
        _lastPageInputAt = Now;
        page.Press(key);
        return true;
    }

    private bool Click(bool isRight)
    {
        if (_cursor is null) return false;
        _lastPageInputAt = Now;
        if (isRight) InputSender.RightClick();
        else InputSender.LeftClick();
        return true;
    }

    private bool GoBack()
    {
        if (_deck is null || !_deck.CanGoBack(_tabs.Active.Id)) return false;
        _deck.GoBack(_tabs.Active.Id);
        return true;
    }

    private bool GoForward()
    {
        if (_deck is null || !_deck.CanGoForward(_tabs.Active.Id)) return false;
        _deck.GoForward(_tabs.Active.Id);
        return true;
    }

    /// <summary>Tabs und Proxy bleiben; die Seite läuft im Hintergrund weiter.</summary>
    private bool Leave()
    {
        CloseKeyboard();
        _lastTvBackAt = default;
        return Context.Navigator.Back();
    }

    private void OpenAddressEntry()
    {
        _keyboard.Target = null;
        _keyboard.IsPassword = false;
        _keyboard.InitialText = "";
        _keyboardPurpose = KeyboardPurpose.Address;
        Refresh();
        _toolbar.AddressButton.Focus();
    }

    /// <summary>Tippt in das Feld, das in der Seite den Fokus hat; ohne gemeldetes Feld auch, z. B. für eigene Eingabeflächen.</summary>
    private void OpenPageKeyboard()
    {
        if (_view != BrowserView.Web) return;
        _keyboard.Target = _deck?.TextTargetFor(_tabs.Active.Id);
        _keyboard.IsPassword = _isFieldFocused && _isPasswordField;
        _keyboard.InitialText = "";
        _keyboardPurpose = KeyboardPurpose.PageField;
        Refresh();
    }

    /// <summary>
    /// Nur das Adressfeld hat den Fokus auf die Leiste geholt. Bei einem Seitenfeld bleibt er im WebView; ihn dort
    /// wegzunehmen, würde das Feld verlassen und die Tastatur gleich wieder öffnen.
    /// </summary>
    private void CloseKeyboard()
    {
        if (_keyboardPurpose == KeyboardPurpose.None) return;
        bool wasAddress = _keyboardPurpose == KeyboardPurpose.Address;
        _keyboardPurpose = KeyboardPurpose.None;
        _keyboard.Target = null;
        Refresh();
        if (wasAddress && _isShown) FocusView();
    }

    /// <summary>Im Adressfeld heißt Enter „öffnen“; in Seitenfeldern ging Enter schon an die Seite und die Tastatur bleibt.</summary>
    private void OnKeyboardSubmitted()
    {
        if (_keyboardPurpose != KeyboardPurpose.Address) return;
        string? url = AddressParser.ToUrl(_keyboard.Text, Context.Settings.Browser.SearchEngine);
        CloseKeyboard();
        if (url is null) return;
        if (_tabs.Active.IsTv) OpenInNewTab(url, isTv: false);
        else LoadIntoActiveTab(url);
        ActiveTabChanged();
    }

    private void OnTextFocus(int tabId, TextFocusMessage message)
    {
        if (tabId != _tabs.Active.Id) return;
        _isFieldFocused = message.IsActive;
        _isPasswordField = message.IsPassword;
        if (!message.IsActive)
        {
            if (_keyboardPurpose == KeyboardPurpose.PageField) CloseKeyboard();
            return;
        }
        if (_keyboardPurpose == KeyboardPurpose.PageField) _keyboard.IsPassword = message.IsPassword;
        else if (_keyboardPurpose == KeyboardPurpose.None && _isShown && Now - _lastPageInputAt <= AutoKeyboardWindow) OpenPageKeyboard();
    }

    /// <summary>Neue Seite oder anderer Tab: das gemeldete Textfeld gibt es nicht mehr.</summary>
    private void LeaveField()
    {
        _isFieldFocused = false;
        _isPasswordField = false;
        if (_keyboardPurpose == KeyboardPurpose.PageField) CloseKeyboard();
    }

    /// <summary>
    /// Handy- und Bildschirmtastatur über Spielen tippen dorthin, wo im Browser gerade geschrieben wird. Die Seite lebt
    /// so lange wie die Konsole, deshalb wird der Vorgänger nur einmal eingehängt.
    /// </summary>
    private void HookTextTarget()
    {
        var fallback = Context.ActiveTextTarget;
        Context.ActiveTextTarget = () => ResolveTextTarget() ?? fallback();
    }

    private ITextTarget? ResolveTextTarget()
    {
        if (!_isShown) return null;
        if (_keyboardPurpose == KeyboardPurpose.Address) return _keyboard;
        return _view == BrowserView.Web && _isFieldFocused ? _deck?.TextTargetFor(_tabs.Active.Id) : null;
    }
}
