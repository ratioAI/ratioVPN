using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using RatioConsole.App.Controls;
using RatioConsole.App.Services;
using RatioConsole.App.Shell;
using RatioConsole.App.Theme;
using RatioConsole.Core.Input;
using RatioConsole.Core.Library;

namespace RatioConsole.App.Pages;

/// <summary>
/// Kontextblatt eines Spiels (X): Favorit, Party, eigenes Cover, Ausblenden und bei eigenen Einträgen Entfernen.
/// Umschalter bleiben offen und zeigen den neuen Zustand; alles, was das Spiel aus der Liste nimmt, schließt das Blatt.
/// </summary>
public sealed class GameOptionsSheet : ConsoleSheet
{
    private const double SidePadding = 96;
    private const double TopPadding = 44;
    /// <summary>Unten bleibt Platz für die Tastenhinweise, die über dem Blatt liegen.</summary>
    private const double BottomPadding = 140;
    private const double ButtonGap = 16;
    private const double MetaGap = 8;
    private const double ButtonRowGap = 36;
    private static readonly IReadOnlyList<Hint> SheetHints = [new(UiAction.Confirm, "OK"), new(UiAction.Back, "Schließen")];

    private readonly GameEntry _game;
    private readonly TextBlock _meta = new() { Margin = new Thickness(0, MetaGap, 0, 0) };
    private readonly Button _favorite;
    private readonly Button _party;
    private readonly Button _hide;
    private readonly Button? _remove;
    private bool _isRemoveArmed;

    public GameOptionsSheet(ConsoleContext context, GameEntry game) : base(context)
    {
        _game = game;
        var title = new TextBlock { Text = game.Title };
        title.SetResourceReference(StyleProperty, "Text.H1");
        _meta.SetResourceReference(StyleProperty, "Text.Body");
        _meta.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, ButtonRowGap, 0, 0) };
        _favorite = AddButton(buttons, "PillButton", ToggleFavorite);
        _party = AddButton(buttons, "PillButton", ToggleParty);
        AddButton(buttons, "PillButton", PickCover).Content = ButtonContent.Create(Icons.Picture, "Cover wählen");
        _hide = AddButton(buttons, "PillButton", ToggleHidden);
        if (game.Source == GameSource.Manual)
        {
            _remove = AddButton(buttons, "DangerPillButton", Remove);
            _remove.Content = ButtonContent.Create(Icons.Delete, "Entfernen");
        }

        var panel = new StackPanel();
        panel.Children.Add(title);
        panel.Children.Add(_meta);
        panel.Children.Add(buttons);
        var sheet = new Border
        {
            Child = panel,
            CornerRadius = new CornerRadius(22, 22, 0, 0),
            Padding = new Thickness(SidePadding, TopPadding, SidePadding, BottomPadding),
        };
        sheet.SetResourceReference(Border.BackgroundProperty, "SheetBrush");
        Content = sheet;
        Refresh();
    }

    public override IReadOnlyList<Hint> Hints => SheetHints;

    protected override FrameworkElement? DefaultFocus() => _favorite;

    private static Button AddButton(Panel panel, string style, Action click)
    {
        var button = new Button { Margin = new Thickness(0, 0, ButtonGap, 0) };
        button.SetResourceReference(StyleProperty, style);
        button.Click += (_, _) => click();
        panel.Children.Add(button);
        return button;
    }

    /// <summary>Aktive Umschalter bekommen eine leichte Akzentfläche, damit der Zustand auch ohne Fokus zu sehen ist.</summary>
    private static void ShowToggle(Button button, string glyph, string text, bool isOn)
    {
        button.Content = ButtonContent.Create(glyph, text);
        if (isOn) button.SetResourceReference(BackgroundProperty, "AccentSoftBrush");
        else button.ClearValue(BackgroundProperty);
    }

    private void Refresh()
    {
        var data = Context.Library.DataFor(_game.Id);
        _meta.Text = GameMeta.Describe(_game.Source, data, DateTimeOffset.Now);
        ShowToggle(_favorite, data.Favorite ? Icons.Star : Icons.StarOutline, "Favorit", data.Favorite);
        ShowToggle(_party, Icons.People, "Party", data.Party);
        ShowToggle(_hide, Icons.Hide, data.Hidden ? "Einblenden" : "Ausblenden", isOn: false);
    }

    private void ToggleFavorite()
    {
        Context.Library.Update(_game.Id, data => data.Favorite = !data.Favorite);
        Refresh();
    }

    private void ToggleParty()
    {
        Context.Library.Update(_game.Id, data => data.Party = !data.Party);
        Refresh();
    }

    private void ToggleHidden()
    {
        Context.Library.Update(_game.Id, data => data.Hidden = !data.Hidden);
        Context.Navigator.CloseSheet();
    }

    /// <summary>Die Dateiauswahl ist eine eigene Seite; das Blatt muss vorher zu, sonst läge es über ihr.</summary>
    private void PickCover()
    {
        var context = Context;
        var game = _game;
        context.Navigator.CloseSheet();
        var startFolder = LibraryModule.StartFolder(context, Environment.SpecialFolder.MyPictures);
        context.Navigator.Navigate(new FilePickerPage(context, "Cover wählen", FilePickerPage.PictureExtensions, startFolder, path =>
        {
            if (path is null) return;
            context.Library.Update(game.Id, data => data.CustomCover = path);
            context.Navigator.ShowToast("Cover geändert", Icons.Picture, ToastKind.Success);
        }));
    }

    /// <summary>Erst nachfragen: der Eintrag ist danach weg, auch wenn die Datei bleibt.</summary>
    private void Remove()
    {
        if (!_isRemoveArmed && _remove is { } button)
        {
            _isRemoveArmed = true;
            button.Content = ButtonContent.Create(Icons.Delete, "Wirklich entfernen?");
            return;
        }
        Context.Navigator.CloseSheet();
        LibraryModule.RemoveManualGame(Context, _game.Id);
    }
}
