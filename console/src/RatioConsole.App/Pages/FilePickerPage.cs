using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using RatioConsole.App.Controls;
using RatioConsole.App.Services;
using RatioConsole.App.Shell;
using RatioConsole.App.Theme;
using RatioConsole.Core.Files;
using RatioConsole.Core.Input;

namespace RatioConsole.App.Pages;

/// <summary>
/// Dateiauswahl für den Controller: Laufwerke, Ordner und passende Dateien als Liste. B geht eine Ebene hoch und in der
/// Laufwerksliste zurück, ohne etwas zu wählen. Gelesen wird im Hintergrund, damit ein langsames Laufwerk nichts blockiert.
/// </summary>
public sealed class FilePickerPage : ConsolePage
{
    private const double SideMargin = 96;
    private const double TitleTop = 110;
    private const double PathTop = 174;
    private const double ListTop = 220;
    private const double ListBottom = 980;
    private const double ListWidth = MainWindow.StageWidth - 2 * SideMargin;
    private const double RowHeight = 76;
    /// <summary>Innenabstand der ListButton-Zeilen; Statuszeile und „…“ richten sich danach aus.</summary>
    private const double ListPadding = 24;
    private const double StatusTop = ListTop + 22;
    private const double GlyphColumn = 56;
    private const double RowGlyphSize = 28;
    /// <summary>L/R springt so viele Zeilen, etwa eine Bildschirmhöhe.</summary>
    private const int PageRows = 9;
    private static readonly Duration ScrollDuration = TimeSpan.FromMilliseconds(180);

    private static readonly IReadOnlyList<Hint> OpenHints = [new(UiAction.Confirm, "Öffnen"), new(UiAction.Back, "Zurück")];
    private static readonly IReadOnlyList<Hint> ChooseHints = [new(UiAction.Confirm, "Wählen"), new(UiAction.Back, "Zurück")];
    private static readonly IReadOnlyList<Hint> EmptyHints = [new(UiAction.Back, "Zurück")];

    private readonly IReadOnlyCollection<string> _extensions;
    private readonly Action<string?> _done;
    private readonly TextBlock _path = new();
    private readonly TextBlock _status = new();
    private readonly StackPanel _list = new();
    private readonly TranslateTransform _listShift = new();
    private readonly List<(Button Button, FolderItem Item)> _rows = [];
    private string? _folder;
    private int _focusIndex;
    private int _listingVersion;
    private double _offset;
    private bool _isFinished;

    /// <summary>Bildformate, die WPF ohne Zusatzcodec lädt; für „Cover wählen“.</summary>
    public static readonly IReadOnlyList<string> PictureExtensions = [".jpg", ".jpeg", ".png"];

    /// <param name="extensions">Wählbare Endungen mit Punkt, z. B. „.exe“.</param>
    /// <param name="startFolder">Erster Ordner; null oder ein fehlender Ordner zeigt die Laufwerke.</param>
    /// <param name="done">Bekommt den gewählten Pfad oder null bei Abbruch, nachdem die Auswahl geschlossen ist.</param>
    public FilePickerPage(ConsoleContext context, string title, IReadOnlyCollection<string> extensions, string? startFolder, Action<string?> done)
        : base(context)
    {
        _extensions = extensions;
        _done = done;

        var root = new Canvas();
        var heading = new TextBlock { Text = title };
        heading.SetResourceReference(StyleProperty, "Text.H1");
        root.Place(heading, SideMargin, TitleTop);
        _path.SetResourceReference(StyleProperty, "Text.Small");
        _path.MaxWidth = ListWidth;
        root.Place(_path, SideMargin, PathTop);

        var viewport = new Canvas { Width = ListWidth, Height = ListBottom - ListTop, ClipToBounds = true };
        _list.RenderTransform = _listShift;
        viewport.Children.Add(_list);
        root.Place(viewport, SideMargin, ListTop);
        _status.SetResourceReference(StyleProperty, "Text.Body");
        _status.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        root.Place(_status, SideMargin + ListPadding, StatusTop);
        Content = root;

        OpenFolder(startFolder is not null && Directory.Exists(startFolder) ? startFolder : null, focusPath: null);
    }

    /// <summary>Das gerade laufende Einlesen; die Vorschau wartet darauf, bevor sie ein Bild macht.</summary>
    internal Task Listing { get; private set; } = Task.CompletedTask;

    public override IReadOnlyList<Hint> Hints =>
        _rows.Count == 0 ? EmptyHints
        : _rows[Math.Clamp(_focusIndex, 0, _rows.Count - 1)].Item.Kind == FolderItemKind.File ? ChooseHints
        : OpenHints;

    public override bool HandleAction(UiAction action)
    {
        if (action is UiAction.Up or UiAction.Down or UiAction.PageLeft or UiAction.PageRight && FocusedRow() is null)
            return DefaultFocus()?.Focus() ?? false;
        switch (action)
        {
            case UiAction.Up:
                return FocusRow(_focusIndex - 1);
            case UiAction.Down:
                return FocusRow(_focusIndex + 1);
            case UiAction.PageLeft:
                return FocusRow(Math.Max(0, _focusIndex - PageRows));
            case UiAction.PageRight:
                return FocusRow(Math.Min(_rows.Count - 1, _focusIndex + PageRows));
            case UiAction.Confirm:
                return FocusedRow() is { } row && OpenItem(row.Item);
            case UiAction.Back:
                return GoUp();
            default:
                return false;
        }
    }

    protected override FrameworkElement? DefaultFocus() =>
        _rows.Count == 0 ? null : _rows[Math.Clamp(_focusIndex, 0, _rows.Count - 1)].Button;

    private (Button Button, FolderItem Item)? FocusedRow()
    {
        int index = _rows.FindIndex(row => row.Button.IsKeyboardFocused);
        return index < 0 ? null : _rows[index];
    }

    private bool FocusRow(int index) =>
        index >= 0 && index < _rows.Count && !_rows[index].Button.IsKeyboardFocused && _rows[index].Button.Focus();

    private bool OpenItem(FolderItem item)
    {
        if (item.Kind == FolderItemKind.File) Finish(item.Path);
        else OpenFolder(item.Path, focusPath: null);
        return true;
    }

    /// <summary>Eine Ebene höher; vom Laufwerk zur Laufwerksliste, von dort zurück ohne Auswahl.</summary>
    private bool GoUp()
    {
        if (_folder is null)
        {
            Finish(null);
            return true;
        }
        OpenFolder(FolderListing.ParentOf(_folder), focusPath: _folder);
        return true;
    }

    private void Finish(string? path)
    {
        if (_isFinished) return;
        _isFinished = true;
        Context.Navigator.Back();
        _done(path);
    }

    private void OpenFolder(string? folder, string? focusPath)
    {
        _folder = folder;
        _path.Text = folder ?? "Laufwerke";
        Listing = LoadAsync(folder, focusPath, ++_listingVersion);
    }

    private async Task LoadAsync(string? folder, string? focusPath, int version)
    {
        var (content, problem) = await Task.Run(() => ReadFolder(folder));
        // Ausdrücklich auf den UI-Thread, auch wenn der Aufruf keinen Synchronisationskontext hatte (Vorschau).
        await Dispatcher.InvokeAsync(() =>
        {
            if (version == _listingVersion && !_isFinished) ShowContent(content, problem, focusPath);
        });
    }

    private (FolderContent Content, string? Problem) ReadFolder(string? folder)
    {
        try
        {
            var content = folder is null ? new FolderContent(FolderListing.ListDrives(), false) : FolderListing.List(folder, _extensions);
            return (content, content.Items.Count == 0 ? "Leer" : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Context.Log.Write($"Dateiauswahl: {folder ?? "Laufwerke"} nicht lesbar: {ex.Message}");
            return (new FolderContent([], false), "Nicht lesbar");
        }
    }

    private void ShowContent(FolderContent content, string? problem, string? focusPath)
    {
        _rows.Clear();
        _list.Children.Clear();
        foreach (var item in content.Items) AddRow(item);
        if (content.IsTruncated) _list.Children.Add(MoreRow());
        _status.Text = problem ?? "";

        _focusIndex = Math.Max(0, _rows.FindIndex(row => IsSamePath(row.Item.Path, focusPath)));
        ScrollTo(_focusIndex, isInstant: true);
        RaiseHintsChanged();
        if (_rows.Count == 0 || !IsInFront) return;
        int target = _focusIndex;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => _rows.ElementAtOrDefault(target).Button?.Focus()));
    }

    private void AddRow(FolderItem item)
    {
        var glyph = ButtonContent.CreateGlyph(GlyphFor(item), RowGlyphSize, new Thickness(0));
        glyph.Width = GlyphColumn;
        glyph.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        var name = new TextBlock { Text = item.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var content = new DockPanel();
        DockPanel.SetDock(glyph, Dock.Left);
        content.Children.Add(glyph);
        content.Children.Add(name);

        var button = new Button { Content = content, Width = ListWidth, Height = RowHeight };
        button.SetResourceReference(StyleProperty, "ListButton");
        int index = _rows.Count;
        button.Click += (_, _) => OpenItem(item);
        button.GotKeyboardFocus += (_, _) => OnRowFocused(index);
        _rows.Add((button, item));
        _list.Children.Add(button);
    }

    /// <summary>Hinweis, dass der Ordner mehr enthält, als die Liste zeigt; nicht wählbar.</summary>
    private static Border MoreRow()
    {
        var more = new TextBlock { Text = "…", VerticalAlignment = VerticalAlignment.Center };
        more.SetResourceReference(StyleProperty, "Text.Body");
        more.SetResourceReference(TextBlock.ForegroundProperty, "TextFaintBrush");
        return new Border { Height = RowHeight, Padding = new Thickness(ListPadding + GlyphColumn, 0, 0, 0), Child = more };
    }

    private string GlyphFor(FolderItem item) => item.Kind switch
    {
        FolderItemKind.Drive => Icons.Drive,
        FolderItemKind.Folder => Icons.Folder,
        _ when PictureExtensions.Contains(Path.GetExtension(item.Path), StringComparer.OrdinalIgnoreCase) => Icons.Picture,
        _ => Icons.App,
    };

    private void OnRowFocused(int index)
    {
        var hintsBefore = Hints;
        _focusIndex = index;
        ScrollTo(index, Context.ReduceMotion);
        if (!ReferenceEquals(hintsBefore, Hints)) RaiseHintsChanged();
    }

    /// <summary>Hält die gewählte Zeile mit einer Zeile Abstand zum Rand sichtbar.</summary>
    private void ScrollTo(int index, bool isInstant)
    {
        double viewport = ListBottom - ListTop;
        double top = Math.Max(0, index - 1) * RowHeight;
        double bottom = Math.Min(_list.Children.Count, index + 2) * RowHeight;
        double offset = _offset;
        if (top < offset) offset = top;
        else if (bottom > offset + viewport) offset = bottom - viewport;
        if (index == 0) offset = 0;
        _offset = offset;

        if (isInstant)
        {
            _listShift.BeginAnimation(TranslateTransform.YProperty, null);
            _listShift.Y = -offset;
            return;
        }
        _listShift.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(-offset, ScrollDuration) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private static bool IsSamePath(string a, string? b) =>
        b is not null && string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);
}
