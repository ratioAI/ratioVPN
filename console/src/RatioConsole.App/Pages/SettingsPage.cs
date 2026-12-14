using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using RatioConsole.App.Controls;
using RatioConsole.App.Pages.Settings;
using RatioConsole.App.Services;
using RatioConsole.App.Shell;
using RatioConsole.Core.Input;

namespace RatioConsole.App.Pages;

/// <summary>
/// Einstellungen: links die Bereiche, rechts die Zeilen des fokussierten Bereichs. Rechts oder A geht in die Zeilen,
/// B (und links außerhalb einer Auswahl) zurück zu den Bereichen, L/R springen zum vorigen oder nächsten Bereich.
/// </summary>
public sealed class SettingsPage : ConsolePage
{
    public const double SideMargin = 96;
    public const double TitleTop = 110;
    public const double BottomMargin = 100;
    public const double ColumnWidth = 420;
    public const double ColumnGap = 64;
    public const double BodyGap = 40;
    private const double SectionIconSize = 26;
    private const double SectionIconBox = 34;
    private const double SectionLabelGap = 18;
    /// <summary>So viel Platz bleibt beim Rollen über und unter der fokussierten Zeile, damit die Nachbarn zu sehen sind.</summary>
    private const double ScrollContext = 90;

    private readonly List<SectionEntry> _sections = [];
    private readonly StackPanel _column = new();
    private readonly StackPanel _rows = new();
    private readonly ScrollViewer _scroller;
    private SectionEntry _active;
    private string? _lastRowKey;
    private int _isRebuildRequested;

    public SettingsPage(ConsoleContext context, SettingsServices services) : base(context)
    {
        _scroller = new ScrollViewer
        {
            Content = _rows,
            Focusable = false,
            CanContentScroll = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        AddSection(new SoundSection(context, services.Audio, services.EqualizerApo));
        AddSection(new DisplaySection(context, services.Display));
        AddSection(new ControllerSection(context, services.Bluetooth));
        AddSection(new NetworkSection(context, services.Wifi));
        AddSection(new VpnSection(context));
        AddSection(new LibrarySection(context));
        AddSection(new SystemSection(context));
        Content = BuildLayout();
        _active = _sections[0];

        AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnFocusChanged), handledEventsToo: true);
        Loaded += (_, _) => _active.Section.Activate();
        Unloaded += (_, _) => _active.Section.Deactivate();
        ShowActive();
    }

    public override IReadOnlyList<Hint> Hints
    {
        get
        {
            if (FocusedRow() is not { } row) return [new(UiAction.Confirm, "Öffnen"), new(UiAction.Back, "Zurück")];
            var hints = new List<Hint>();
            if (row.ConfirmText is { } confirm) hints.Add(new Hint(UiAction.Confirm, confirm));
            if (row.InfoText is not null) hints.Add(new Hint(UiAction.Info, "Info"));
            hints.Add(new Hint(UiAction.Back, "Zurück"));
            return hints;
        }
    }

    public override bool HandleAction(UiAction action)
    {
        if (action is UiAction.PageLeft or UiAction.PageRight) return JumpSection(action == UiAction.PageRight ? 1 : -1);
        return FocusedRow() is { } row ? HandleInRows(row, action) : HandleInColumn(action);
    }

    /// <summary>Nach einem Blatt (Info, Rückfrage) steht der Fokus wieder auf der Zeile, auch wenn sie neu gebaut wurde.</summary>
    protected override FrameworkElement DefaultFocus() => FindRow(_lastRowKey) ?? (FrameworkElement)_active.Button;

    private Grid BuildLayout()
    {
        var title = new TextBlock { Text = "Einstellungen" };
        title.SetResourceReference(StyleProperty, "Text.H1");
        var body = new Grid { Margin = new Thickness(0, BodyGap, 0, 0) };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ColumnWidth) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ColumnGap) });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(_scroller, 2);
        body.Children.Add(_column);
        body.Children.Add(_scroller);

        var root = new Grid { Margin = new Thickness(SideMargin, TitleTop, SideMargin, BottomMargin) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        Grid.SetRow(body, 1);
        root.Children.Add(title);
        root.Children.Add(body);
        return root;
    }

    private void AddSection(SettingsSection section)
    {
        var icon = new TextBlock { Text = section.Glyph, Width = SectionIconBox };
        icon.SetResourceReference(StyleProperty, "Text.Icon");
        icon.FontSize = SectionIconSize;
        var label = new TextBlock { Text = section.Title, Margin = new Thickness(SectionLabelGap, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(StyleProperty, "Text.Body");
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(icon);
        content.Children.Add(label);
        var button = new Button { Content = content, Margin = new Thickness(0, 0, 0, SettingRow.RowGap) };
        button.SetResourceReference(StyleProperty, "ListButton");
        button.Click += (_, _) => EnterRows();

        section.RowsChanged += RequestRebuild;
        _sections.Add(new SectionEntry(section, button, icon));
        _column.Children.Add(button);
    }

    private bool HandleInColumn(UiAction action) => action switch
    {
        UiAction.Up or UiAction.Down => FocusMover.Move(_column, action),
        UiAction.Right or UiAction.Confirm => EnterRows(),
        UiAction.Back => Context.Navigator.Back(),
        _ => false,
    };

    private bool HandleInRows(SettingRow row, UiAction action)
    {
        switch (action)
        {
            case UiAction.Up or UiAction.Down:
                return FocusMover.Move(_rows, action);
            case UiAction.Left or UiAction.Right when row.Kind == SettingKind.Choice:
                return RefreshHintsIfHandled(row.Step(action == UiAction.Right ? 1 : -1));
            case UiAction.Left or UiAction.Back:
                return _active.Button.Focus();
            case UiAction.Confirm:
                return RefreshHintsIfHandled(row.Activate());
            case UiAction.Info when row.InfoText is { } text:
                Context.Navigator.ShowSheet(new InfoSheet(Context, row.Label, text));
                return true;
            default:
                return false;
        }
    }

    /// <summary>Hinweise können vom Wert abhängen (vorgemerkter Modus: „Anwenden“, Lautstärke: „Stumm“/„Ton an“).</summary>
    private bool RefreshHintsIfHandled(bool isHandled)
    {
        if (isHandled) RaiseHintsChanged();
        return isHandled;
    }

    private bool EnterRows()
    {
        var target = FindRow(_lastRowKey) ?? _rows.Children.OfType<SettingRow>().FirstOrDefault();
        return target?.Focus() ?? false;
    }

    private bool JumpSection(int direction)
    {
        int index = _sections.IndexOf(_active) + direction;
        if (index < 0 || index >= _sections.Count) return false;
        return _sections[index].Button.Focus();
    }

    private void Select(SectionEntry entry)
    {
        if (entry == _active) return;
        _active.Section.Deactivate();
        _active = entry;
        _lastRowKey = null;
        ShowActive();
    }

    /// <summary>Der gewählte Bereich bleibt hinterlegt, auch wenn der Fokus rechts in seinen Zeilen steht.</summary>
    private void ShowActive()
    {
        foreach (var entry in _sections)
        {
            bool isActive = entry == _active;
            if (isActive) entry.Button.SetResourceReference(BackgroundProperty, "SurfaceHighBrush");
            else entry.Button.ClearValue(BackgroundProperty);
            entry.Icon.SetResourceReference(TextBlock.ForegroundProperty, isActive ? "AccentBrush" : "TextDimBrush");
        }
        if (IsLoaded) _active.Section.Activate();
        RebuildRows();
        _scroller.ScrollToTop();
    }

    private void OnFocusChanged(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is SettingRow row && _rows.IsAncestorOf(row))
        {
            _lastRowKey = row.Key;
            row.BringIntoView(new Rect(0, -ScrollContext, row.ActualWidth, row.ActualHeight + 2 * ScrollContext));
        }
        else if (_sections.FirstOrDefault(s => ReferenceEquals(s.Button, e.NewFocus)) is { } entry)
        {
            Select(entry);
        }
        RaiseHintsChanged();
    }

    /// <summary>
    /// Kann aus einem Hintergrund-Thread kommen (VPN); mehrere Meldungen ergeben einen Neubau auf dem UI-Thread. Gebaut wird
    /// immer der Bereich, der dann zu sehen ist, damit eine Meldung kurz vor einem Bereichswechsel nicht verloren geht.
    /// </summary>
    private void RequestRebuild()
    {
        if (Interlocked.Exchange(ref _isRebuildRequested, 1) == 1) return;
        Dispatcher.BeginInvoke(() =>
        {
            Interlocked.Exchange(ref _isRebuildRequested, 0);
            RebuildRows();
        });
    }

    /// <summary>Baut die Zeilen neu und gibt einer fokussierten Zeile den Fokus zurück (gleicher Schlüssel, sonst gleiche Stelle).</summary>
    private void RebuildRows()
    {
        var focused = FocusedRow();
        int focusedIndex = focused is null ? -1 : _rows.Children.IndexOf(focused);
        _rows.Children.Clear();
        foreach (var row in _active.Section.BuildRows()) _rows.Children.Add(row);
        if (focused is null) return;

        var again = FindRow(focused.Key) ?? _rows.Children.OfType<SettingRow>().ElementAtOrDefault(Math.Min(focusedIndex, _rows.Children.Count - 1));
        FrameworkElement target = again ?? _active.Button;
        // Gleich fokussieren, damit eine schon wartende Eingabe die neue Zeile trifft; klappt das vor dem Layout nicht, danach.
        if (!target.Focus()) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => target.Focus());
    }

    private SettingRow? FocusedRow() => Keyboard.FocusedElement is SettingRow row && _rows.IsAncestorOf(row) ? row : null;

    private SettingRow? FindRow(string? key) =>
        key is null ? null : _rows.Children.OfType<SettingRow>().FirstOrDefault(r => r.Key == key);

    private sealed record SectionEntry(SettingsSection Section, Button Button, TextBlock Icon);
}
