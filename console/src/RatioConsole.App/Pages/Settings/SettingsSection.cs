using System;
using System.Collections.Generic;
using RatioConsole.App.Controls;
using RatioConsole.App.Services;
using RatioConsole.App.Shell;

namespace RatioConsole.App.Pages.Settings;

/// <summary>
/// Ein Bereich der Einstellungen (Ton, Bild …). Er baut seine Zeilen aus den Diensten und hört, solange er sichtbar ist,
/// auf Änderungen (Controller, VPN, Updates); dann meldet er <see cref="RowsChanged"/> und die Seite baut neu.
/// </summary>
public abstract class SettingsSection
{
    private bool _isActive;

    protected SettingsSection(ConsoleContext context) => Context = context;

    public abstract string Title { get; }
    public abstract string Glyph { get; }

    /// <summary>Die Zeilen sind veraltet. Kann aus einem Hintergrund-Thread kommen; die Seite wechselt selbst auf den UI-Thread.</summary>
    public event Action? RowsChanged;

    protected ConsoleContext Context { get; }

    /// <summary>Baut die Zeilen mit den aktuellen Werten; wird bei jedem Anzeigen und nach <see cref="RowsChanged"/> gerufen.</summary>
    public abstract IEnumerable<SettingRow> BuildRows();

    /// <summary>Der Bereich ist zu sehen: Suchen starten, auf Ereignisse hören. Mehrfaches Rufen schadet nicht.</summary>
    public void Activate()
    {
        if (_isActive) return;
        _isActive = true;
        OnActivated();
    }

    public void Deactivate()
    {
        if (!_isActive) return;
        _isActive = false;
        OnDeactivated();
    }

    protected virtual void OnActivated()
    {
    }

    protected virtual void OnDeactivated()
    {
    }

    protected void RaiseRowsChanged() => RowsChanged?.Invoke();

    protected void ShowError(string text, string glyph) => Context.Navigator.ShowToast(text, glyph, ToastKind.Error);
}
