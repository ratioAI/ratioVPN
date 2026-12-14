using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using RatioConsole.App.Controls;
using RatioConsole.App.Services;
using RatioConsole.App.Shell;
using RatioConsole.Core.Input;

namespace RatioConsole.App.Pages;

/// <summary>
/// Fragt einen Text über die Bildschirmtastatur ab (Suchbegriff, WLAN-Passwort …). Fertig liefert den Text,
/// Schließen liefert null. Solange das Blatt offen ist, tippt auch die Handy-Tastatur hier hinein.
/// </summary>
public sealed class TextPromptSheet : ConsoleSheet
{
    public const double TitleTop = 36;
    public const double HintBarRoom = 100;

    private readonly TextPromptRequest _request;
    private readonly OnScreenKeyboard _keyboard = new() { ShowSurface = false };
    private Func<ITextTarget>? _previousTarget;
    private Func<ITextTarget>? _ownTarget;
    private bool _isFinished;

    public TextPromptSheet(ConsoleContext context, TextPromptRequest request) : base(context)
    {
        _request = request;
        _keyboard.InitialText = request.InitialText;
        _keyboard.IsPassword = request.IsPassword;
        _keyboard.Submitted += () => Finish(_keyboard.Text);
        _keyboard.Closed += () => Finish(null);

        var title = new TextBlock
        {
            Text = request.Title,
            Width = OnScreenKeyboard.KeysWidth,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, TitleTop, 0, 0),
        };
        title.SetResourceReference(StyleProperty, "Text.H1");

        var panel = new StackPanel();
        panel.Children.Add(title);
        panel.Children.Add(_keyboard);
        panel.Children.Add(new Border { Height = HintBarRoom });

        var sheet = new Border
        {
            CornerRadius = new CornerRadius(OnScreenKeyboard.SurfaceRadius, OnScreenKeyboard.SurfaceRadius, 0, 0),
            Child = panel,
        };
        sheet.SetResourceReference(Border.BackgroundProperty, "SheetBrush");
        Content = sheet;
        Focusable = true;
        FocusVisualStyle = null;
        Unloaded += (_, _) => Finish(null);
    }

    public override IReadOnlyList<Hint> Hints => _keyboard.Hints;

    public override bool HandleAction(UiAction action) => _keyboard.HandleAction(action);

    /// <summary>Das Blatt nimmt selbst den Fokus, damit der Sucher nicht an der Kachel dahinter hängen bleibt.</summary>
    public override void OnShown()
    {
        Focus();
        if (_isFinished || _previousTarget is not null) return;
        _previousTarget = Context.ActiveTextTarget;
        _ownTarget = () => _keyboard;
        Context.ActiveTextTarget = _ownTarget;
    }

    /// <summary>Läuft genau einmal, auch wenn das Blatt von außen geschlossen wird (Home, anderes Blatt).</summary>
    private void Finish(string? result)
    {
        if (_isFinished) return;
        _isFinished = true;
        // Hat inzwischen ein anderes Modul das Ziel gesetzt, bleibt dessen Wert stehen.
        if (_previousTarget is not null && Context.ActiveTextTarget == _ownTarget) Context.ActiveTextTarget = _previousTarget;
        if (ReferenceEquals(Context.Navigator.CurrentSheet, this)) Context.Navigator.CloseSheet();
        _request.Done(result);
    }
}
