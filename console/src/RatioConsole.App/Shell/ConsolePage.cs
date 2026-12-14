using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RatioConsole.App.Controls;
using RatioConsole.App.Services;
using RatioConsole.Core.Input;

namespace RatioConsole.App.Shell;

/// <summary>
/// Grundlage aller Seiten: Steuerkreuz bewegt den Fokus räumlich, A löst aus, B geht zurück.
/// Beim Zurückkehren steht der Fokus wieder dort, wo er vorher war.
/// </summary>
public abstract class ConsolePage : UserControl, IActionHandler
{
    private IInputElement? _lastFocused;

    protected ConsolePage(ConsoleContext context)
    {
        Context = context;
        Focusable = false;
        KeyboardNavigation.SetDirectionalNavigation(this, KeyboardNavigationMode.None);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.None);
    }

    public ConsoleContext Context { get; }

    public virtual IReadOnlyList<Hint> Hints { get; } = [new(UiAction.Confirm, "OK"), new(UiAction.Back, "Zurück")];

    public event Action? HintsChanged;

    /// <summary>Bild für das Umgebungslicht, solange die Seite sichtbar ist (null = kein Bild).</summary>
    public virtual string? AmbientImage => null;

    public virtual bool HandleAction(UiAction action)
    {
        if (action.IsDirection()) return FocusMover.Move(this, action);
        return action switch
        {
            UiAction.Confirm => UiInvoke.Activate(Keyboard.FocusedElement),
            UiAction.Back => Context.Navigator.Back(),
            _ => false,
        };
    }

    /// <summary>Wird gerufen, sobald die Seite angezeigt wird; stellt den Fokus wieder her.</summary>
    public virtual void OnShown()
    {
        if (_lastFocused is FrameworkElement last && IsAncestorOf(last) && last.IsVisible && last.Focus()) return;
        var preferred = DefaultFocus();
        if (preferred is not null && preferred.Focus()) return;
        FocusMover.FocusFirst(this);
    }

    /// <summary>Wird gerufen, bevor eine andere Seite oder ein Blatt darüber erscheint.</summary>
    public virtual void OnHidden()
    {
        if (Keyboard.FocusedElement is DependencyObject focused && IsAncestorOf(focused)) _lastFocused = (IInputElement)focused;
    }

    /// <summary>Oberste Seite ohne Blatt darüber; gilt auch während eines Spiels, wenn das Fenster gerade nicht aktiv ist.</summary>
    protected bool IsInFront => Context.Navigator.CurrentPage == this && Context.Navigator.CurrentSheet is null;

    /// <summary>Element, das beim ersten Anzeigen den Fokus bekommt; null = das oberste linke.</summary>
    protected virtual FrameworkElement? DefaultFocus() => null;

    protected void RaiseHintsChanged() => HintsChanged?.Invoke();
}

/// <summary>Blatt, das von unten über der Seite erscheint (Kontextmenü, Ein/Aus, Auswahl). B schließt es.</summary>
public abstract class ConsoleSheet : ConsolePage
{
    protected ConsoleSheet(ConsoleContext context) : base(context)
    {
        VerticalAlignment = VerticalAlignment.Bottom;
    }

    public override bool HandleAction(UiAction action)
    {
        if (action == UiAction.Back)
        {
            Context.Navigator.CloseSheet();
            return true;
        }
        return base.HandleAction(action);
    }
}
