using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RatioConsole.App.Browser;
using RatioConsole.App.Controls;
using RatioConsole.App.Services;
using RatioConsole.App.Shell;
using RatioConsole.App.Theme;
using RatioConsole.Core.Browser;
using RatioConsole.Core.Input;

namespace RatioConsole.App.Pages;

/// <summary>Tabs des Browsers als Liste: A öffnet einen Tab, X schließt ihn, die letzte Zeile öffnet einen neuen.</summary>
public sealed class TabListSheet : ConsoleSheet
{
    public const double SheetTop = 40;
    public const double TitleGap = 24;
    public const double RowHeight = 68;
    public const double RowGap = 4;
    public const double IconSize = 24;
    public const double HintBarRoom = 120;
    public const double HostOpacity = 0.7;

    private readonly TabList _tabs;
    private readonly Action<int> _select;
    private readonly Action<int> _close;
    private readonly Action _addTab;
    private readonly StackPanel _rows = new();
    private bool _isTabFocused;

    /// <param name="select">Wählt einen Tab; das Blatt schließt danach.</param>
    /// <param name="close">Schließt einen Tab; das Blatt bleibt offen.</param>
    public TabListSheet(ConsoleContext context, TabList tabs, Action<int> select, Action<int> close, Action addTab) : base(context)
    {
        _tabs = tabs;
        _select = select;
        _close = close;
        _addTab = addTab;

        var title = new TextBlock { Text = "Tabs", Margin = new Thickness(0, 0, 0, TitleGap) };
        title.SetResourceReference(StyleProperty, "Text.H1");
        var panel = new StackPanel { Margin = new Thickness(BrowserPage.SideMargin, SheetTop, BrowserPage.SideMargin, HintBarRoom) };
        panel.Children.Add(title);
        panel.Children.Add(_rows);
        var sheet = new Border
        {
            CornerRadius = new CornerRadius(OnScreenKeyboard.SurfaceRadius, OnScreenKeyboard.SurfaceRadius, 0, 0),
            Child = panel,
        };
        sheet.SetResourceReference(Border.BackgroundProperty, "SheetBrush");
        Content = sheet;
        BuildRows();
    }

    public override IReadOnlyList<Hint> Hints => _isTabFocused
        ? [new(UiAction.Confirm, "Öffnen"), new(UiAction.Options, "Schließen"), new(UiAction.Back, "Zurück")]
        : [new(UiAction.Confirm, "Öffnen"), new(UiAction.Back, "Zurück")];

    public override bool HandleAction(UiAction action)
    {
        if (action != UiAction.Options) return base.HandleAction(action);
        if (Keyboard.FocusedElement is not Button { Tag: int tabId } focused) return false;
        int index = _rows.Children.IndexOf(focused);
        _close(tabId);
        BuildRows();
        FocusRow(Math.Min(index, _tabs.Tabs.Count - 1));
        return true;
    }

    protected override FrameworkElement? DefaultFocus() => _rows.Children[_tabs.ActiveIndex] as FrameworkElement;

    private void BuildRows()
    {
        _rows.Children.Clear();
        foreach (var tab in _tabs.Tabs)
        {
            int tabId = tab.Id;
            string? host = tab.Url is null ? null : TabList.TitleFor(tab.Url);
            var row = Row(tab.IsTv ? Icons.Display : Icons.Globe, tab.Title, host, tab.Id == _tabs.Active.Id, () => Choose(() => _select(tabId)));
            row.Tag = tabId;
            _rows.Children.Add(row);
        }
        var add = Row(Icons.Add, "Neuer Tab", null, isActive: false, () => Choose(_addTab));
        add.IsEnabled = !_tabs.IsFull;
        _rows.Children.Add(add);
    }

    private void Choose(Action action)
    {
        Context.Navigator.CloseSheet();
        action();
    }

    private void FocusRow(int index)
    {
        if (index >= 0 && _rows.Children[index] is Button row) row.Focus();
    }

    private Button Row(string glyph, string title, string? host, bool isActive, Action click)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(ButtonContent.Caption(title, "Text.Body"));
        if (host is not null)
        {
            var hostText = ButtonContent.Caption(host, "Text.Small");
            hostText.Opacity = HostOpacity;
            text.Children.Add(hostText);
        }
        var content = new DockPanel();
        var icon = ButtonContent.Glyph(glyph, IconSize);
        icon.Margin = new Thickness(0, 0, ButtonContent.GlyphGap * 2, 0);
        DockPanel.SetDock(icon, Dock.Left);
        content.Children.Add(icon);
        if (isActive)
        {
            var check = ButtonContent.Glyph(Icons.Check, IconSize);
            DockPanel.SetDock(check, Dock.Right);
            content.Children.Add(check);
        }
        content.Children.Add(text);

        var row = ButtonContent.Pill(content, click, "ListButton");
        row.MinHeight = RowHeight;
        row.Margin = new Thickness(0, 0, 0, RowGap);
        row.GotKeyboardFocus += (_, _) => OnRowFocused(row.Tag is int);
        return row;
    }

    private void OnRowFocused(bool isTab)
    {
        if (isTab == _isTabFocused) return;
        _isTabFocused = isTab;
        RaiseHintsChanged();
    }
}
