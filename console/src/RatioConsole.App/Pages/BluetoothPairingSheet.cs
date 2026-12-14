using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RatioConsole.App.Controls;
using RatioConsole.App.Overlay;
using RatioConsole.App.Services;
using RatioConsole.App.Shell;
using RatioConsole.App.Theme;
using RatioConsole.Core.Input;

namespace RatioConsole.App.Pages;

/// <summary>
/// Neue Controller per Bluetooth koppeln: sucht beim Öffnen und mit Y nach Geräten in Kopplungsbereitschaft, A koppelt.
/// Die Anleitung steht hinter dem ⓘ und klappt im Blatt selbst auf, weil ein zweites Blatt dieses ersetzen würde.
/// </summary>
public sealed class BluetoothPairingSheet : ConsoleSheet
{
    public const double ListWidth = 1100;
    public const int VisibleRows = 4;
    private const double RowHeight = 82;
    private const double IconSize = 24;
    private const double IconGap = 18;
    private const double StatusGap = 24;
    private const string Instructions = "Am Controller die Kopplungstaste drücken, bis die Lichter laufen. Dann mit Y neu suchen und den Controller wählen.";

    private readonly IBluetoothPairing _bluetooth;
    private readonly TextBlock _status = new();
    private readonly TextBlock _instructions = new() { Text = Instructions, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly StackPanel _list = new();
    private bool _isSearching;
    private bool _isPairing;

    public BluetoothPairingSheet(ConsoleContext context, IBluetoothPairing bluetooth) : base(context)
    {
        _bluetooth = bluetooth;
        _status.SetResourceReference(StyleProperty, "Text.Body");
        _status.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        _status.Margin = new Thickness(0, 0, 0, StatusGap);
        _instructions.SetResourceReference(StyleProperty, "Text.Body");
        _instructions.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        _instructions.Margin = new Thickness(0, 0, 0, StatusGap);

        var scroller = new ScrollViewer
        {
            Content = _list,
            MaxHeight = VisibleRows * RowHeight,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            Focusable = false,
        };
        var body = new StackPanel { MaxWidth = ListWidth, HorizontalAlignment = HorizontalAlignment.Left };
        body.Children.Add(SheetFrame.Title("Controller koppeln"));
        body.Children.Add(_instructions);
        body.Children.Add(_status);
        body.Children.Add(scroller);
        Content = SheetFrame.Wrap(body);
        AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, _) => RaiseHintsChanged()), handledEventsToo: true);
        _ = SearchAsync();
    }

    public override IReadOnlyList<Hint> Hints
    {
        get
        {
            var hints = new List<Hint>();
            bool isOnDevice = Keyboard.FocusedElement is Button button && _list.IsAncestorOf(button);
            if (isOnDevice && !_isPairing) hints.Add(new Hint(UiAction.Confirm, "Koppeln"));
            hints.Add(new Hint(UiAction.Search, "Suchen"));
            hints.Add(new Hint(UiAction.Info, "Info"));
            hints.Add(new Hint(UiAction.Back, "Zurück"));
            return hints;
        }
    }

    public override bool HandleAction(UiAction action)
    {
        switch (action)
        {
            case UiAction.Search:
                _ = SearchAsync();
                return true;
            case UiAction.Info:
                _instructions.Visibility = _instructions.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
                return true;
            default:
                return base.HandleAction(action);
        }
    }

    private bool IsShown => ReferenceEquals(Context.Navigator.CurrentSheet, this);

    private async Task SearchAsync()
    {
        if (_isSearching || _isPairing) return;
        _isSearching = true;
        ShowStatus("Suche läuft …");
        _list.Children.Clear();
        var devices = await _bluetooth.FindUnpairedAsync();
        _isSearching = false;
        ShowStatus(devices.Count == 0 ? "Keine Geräte gefunden" : null);
        foreach (var device in devices) _list.Children.Add(CreateRow(device));
        if (IsShown) FocusMover.FocusFirst(_list);
        RaiseHintsChanged();
    }

    private async Task PairAsync(BluetoothCandidate device)
    {
        if (_isPairing || _isSearching) return;
        _isPairing = true;
        ShowStatus($"Kopple {device.Name} …");
        RaiseHintsChanged();
        bool isPaired = await _bluetooth.PairAsync(device);
        _isPairing = false;
        if (isPaired) Context.Navigator.ShowToast($"{device.Name} gekoppelt", Icons.Bluetooth, ToastKind.Success);
        else Context.Navigator.ShowToast("Koppeln fehlgeschlagen", Icons.Bluetooth, ToastKind.Error);
        if (IsShown) await SearchAsync();
    }

    private void ShowStatus(string? text)
    {
        _status.Text = text ?? "";
        _status.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private Button CreateRow(BluetoothCandidate device)
    {
        var icon = OverlayParts.DimIcon(Icons.Bluetooth, IconSize);
        var name = new TextBlock { Text = device.Name, Margin = new Thickness(IconGap, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        name.SetResourceReference(StyleProperty, "Text.Body");
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(icon);
        content.Children.Add(name);
        var row = new Button { Content = content, Margin = new Thickness(0, 0, 0, SettingRow.RowGap) };
        row.SetResourceReference(StyleProperty, "ListButton");
        row.Click += (_, _) => _ = PairAsync(device);
        return row;
    }
}
