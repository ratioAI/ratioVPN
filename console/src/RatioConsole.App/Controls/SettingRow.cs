using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using RatioConsole.App.Theme;

namespace RatioConsole.App.Controls;

public enum SettingKind
{
    /// <summary>„◀ Wert ▶“; links/rechts ändern den Wert.</summary>
    Choice,
    /// <summary>Schalter; A schaltet um.</summary>
    Toggle,
    /// <summary>„›“; A führt etwas aus oder öffnet etwas.</summary>
    Action,
    /// <summary>Zeigt nur einen Wert.</summary>
    Info,
}

/// <summary>
/// Zeile der Einstellungen: Bezeichnung links, Wert rechts, Fokus als Akzentfläche wie in Listen. Links/rechts und A
/// leitet die Seite an <see cref="Step"/> und <see cref="Activate"/> weiter. Mit Infotext steht ein ⓘ hinter der Bezeichnung.
/// </summary>
public abstract class SettingRow : Button
{
    public const double RowGap = 6;
    /// <summary>Lange Namen (WLAN, Geräte) werden gekürzt, bevor sie in den Wert rechts laufen.</summary>
    private const double LabelMaxWidth = 680;
    private const double ValueMaxWidth = 440;
    private const double ValueGap = 14;
    private const double ArrowSize = 16;
    private const double InfoMarkSize = 18;

    private readonly TextBlock _infoMark = new() { Text = Icons.Info, Visibility = Visibility.Collapsed };

    private SettingRow(string key, string label, SettingKind kind)
    {
        Key = key;
        Label = label;
        Kind = kind;
        SetResourceReference(StyleProperty, "ListButton");
        Margin = new Thickness(0, 0, 0, RowGap);

        var labelText = new TextBlock { Text = label, MaxWidth = LabelMaxWidth, VerticalAlignment = VerticalAlignment.Center };
        labelText.SetResourceReference(StyleProperty, "Text.Body");
        _infoMark.SetResourceReference(StyleProperty, "Text.Icon");
        _infoMark.FontSize = InfoMarkSize;
        _infoMark.Margin = new Thickness(ValueGap, 0, 0, 0);
        _infoMark.SetResourceReference(TextBlock.ForegroundProperty, "TextFaintBrush");
        var labelArea = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        labelArea.Children.Add(labelText);
        labelArea.Children.Add(_infoMark);

        var layout = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(ValueArea, Dock.Right);
        layout.Children.Add(ValueArea);
        layout.Children.Add(labelArea);
        Content = layout;
    }

    public string Key { get; }
    public string Label { get; }
    public SettingKind Kind { get; }

    /// <summary>Erklärung hinter dem ⓘ; die Taste − zeigt sie.</summary>
    public string? InfoText { get; private set; }

    /// <summary>Hinweis für A; null, wenn A in dieser Zeile nichts tut.</summary>
    public virtual string? ConfirmText => null;

    /// <summary>Rechter Teil der Zeile: Wert, Pfeile, Schalter oder Zusätze.</summary>
    private StackPanel ValueArea { get; } = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>Stelle im Wertbereich, an der <see cref="WithAdornment"/> einfügt.</summary>
    private protected virtual int AdornmentIndex => ValueArea.Children.Count;

    public static SettingRow Choice(string key, string label, ISettingChoice choice) => new ChoiceRow(key, label, choice);

    /// <param name="isOn">Liest den Zustand; die Zeile fragt nach jedem Umschalten neu, denn manches gilt erst nach einer Rückfrage.</param>
    public static SettingRow Toggle(string key, string label, Func<bool> isOn, Action<bool> setOn) => new ToggleRow(key, label, isOn, setOn);

    public static SettingRow Action(string key, string label, string? value, string actionText, Action run) =>
        new ActionRow(key, label, value, actionText, run);

    public static SettingRow Info(string key, string label, string? value) => new InfoRow(key, label, value);

    /// <summary>Setzt die Erklärung hinter dem ⓘ; null oder leer = keine.</summary>
    public SettingRow WithInfo(string? text)
    {
        InfoText = string.IsNullOrEmpty(text) ? null : text;
        _infoMark.Visibility = InfoText is null ? Visibility.Collapsed : Visibility.Visible;
        return this;
    }

    /// <summary>Hängt ein kleines Element hinter den Wert, z. B. Schloss und Empfangsbalken eines WLANs.</summary>
    public SettingRow WithAdornment(FrameworkElement adornment)
    {
        adornment.Margin = new Thickness(ValueGap, 0, 0, 0);
        ValueArea.Children.Insert(AdornmentIndex, adornment);
        return this;
    }

    /// <summary>Links (-1) oder rechts (1) in einer Auswahl; false, wenn sich nichts ändert.</summary>
    public virtual bool Step(int direction) => false;

    /// <summary>Taste A; false, wenn A in dieser Zeile nichts tut.</summary>
    public virtual bool Activate() => false;

    protected override void OnClick() => Activate();

    private static TextBlock ValueText(string? text)
    {
        var value = new TextBlock { Text = text ?? "", MaxWidth = ValueMaxWidth, VerticalAlignment = VerticalAlignment.Center };
        value.SetResourceReference(StyleProperty, "Text.Body");
        value.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        return value;
    }

    private static TextBlock Arrow(string glyph, double size)
    {
        var arrow = new TextBlock { Text = glyph };
        arrow.SetResourceReference(StyleProperty, "Text.Icon");
        arrow.FontSize = size;
        return arrow;
    }

    private sealed class ChoiceRow : SettingRow
    {
        private const double FlagWidth = 36;
        private const double FlagHeight = 27;

        private readonly ISettingChoice _choice;
        private readonly TextBlock _value = ValueText(null);
        private readonly TextBlock _left = Arrow(Icons.ChevronLeft, ArrowSize);
        private readonly TextBlock _right = Arrow(Icons.ChevronRight, ArrowSize);
        private readonly Image _flag = new() { Width = FlagWidth, Height = FlagHeight, VerticalAlignment = VerticalAlignment.Center };

        public ChoiceRow(string key, string label, ISettingChoice choice) : base(key, label, SettingKind.Choice)
        {
            _choice = choice;
            _left.Margin = new Thickness(0, 0, ValueGap, 0);
            _flag.Margin = new Thickness(0, 0, ValueGap, 0);
            _right.Margin = new Thickness(ValueGap, 0, 0, 0);
            ValueArea.Children.Add(_left);
            ValueArea.Children.Add(_flag);
            ValueArea.Children.Add(_value);
            ValueArea.Children.Add(_right);
            ShowValue();
        }

        public override string? ConfirmText => _choice.ConfirmText;

        public override bool Step(int direction)
        {
            if (!_choice.Step(direction)) return false;
            ShowValue();
            return true;
        }

        public override bool Activate()
        {
            if (!_choice.Confirm()) return false;
            ShowValue();
            return true;
        }

        /// <summary>Ein vorgemerkter Wert leuchtet in Akzentfarbe; ein Pfeil am Ende der Liste verblasst.</summary>
        private void ShowValue()
        {
            _value.Text = _choice.ValueText;
            _value.SetResourceReference(TextBlock.ForegroundProperty, _choice.IsPending ? "AccentBrush" : "TextDimBrush");
            _flag.Source = _choice.ValueImage;
            _flag.Visibility = _choice.ValueImage is null ? Visibility.Collapsed : Visibility.Visible;
            _left.SetResourceReference(TextBlock.ForegroundProperty, _choice.CanStep(-1) ? "TextDimBrush" : "LineBrush");
            _right.SetResourceReference(TextBlock.ForegroundProperty, _choice.CanStep(1) ? "TextDimBrush" : "LineBrush");
        }
    }

    /// <summary>Pillenförmiger Schalter: an mit Akzentfarbe und Knopf rechts, aus als Linie mit Knopf links.</summary>
    private sealed class ToggleRow : SettingRow
    {
        private const string ToggleText = "Umschalten";
        private const double SwitchWidth = 64;
        private const double SwitchHeight = 36;
        private const double KnobSize = 28;
        private const double KnobInset = 4;

        private readonly Func<bool> _isOn;
        private readonly Action<bool> _setOn;
        private readonly Ellipse _knob = new()
        {
            Width = KnobSize,
            Height = KnobSize,
            Margin = new Thickness(KnobInset, 0, KnobInset, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        private readonly Border _track = new() { Width = SwitchWidth, Height = SwitchHeight, CornerRadius = new CornerRadius(SwitchHeight / 2) };

        public ToggleRow(string key, string label, Func<bool> isOn, Action<bool> setOn) : base(key, label, SettingKind.Toggle)
        {
            _isOn = isOn;
            _setOn = setOn;
            _track.Child = _knob;
            ValueArea.Children.Add(_track);
            ShowState();
        }

        public override string? ConfirmText => ToggleText;

        public override bool Activate()
        {
            _setOn(!_isOn());
            ShowState();
            return true;
        }

        private void ShowState()
        {
            bool isOn = _isOn();
            _track.SetResourceReference(Border.BackgroundProperty, isOn ? "AccentBrush" : "LineBrush");
            _knob.SetResourceReference(Shape.FillProperty, isOn ? "InkBrush" : "TextDimBrush");
            _knob.HorizontalAlignment = isOn ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        }
    }

    private sealed class ActionRow : SettingRow
    {
        private const double ChevronSize = 18;

        private readonly Action _run;
        private readonly string _actionText;

        public ActionRow(string key, string label, string? value, string actionText, Action run) : base(key, label, SettingKind.Action)
        {
            _run = run;
            _actionText = actionText;
            var chevron = Arrow(Icons.ChevronRight, ChevronSize);
            chevron.Margin = new Thickness(ValueGap, 0, 0, 0);
            ValueArea.Children.Add(ValueText(value));
            ValueArea.Children.Add(chevron);
        }

        public override string? ConfirmText => _actionText;

        /// <summary>Zusätze stehen vor dem „›“, damit es am rechten Rand bleibt.</summary>
        private protected override int AdornmentIndex => ValueArea.Children.Count - 1;

        public override bool Activate()
        {
            _run();
            return true;
        }
    }

    private sealed class InfoRow : SettingRow
    {
        public InfoRow(string key, string label, string? value) : base(key, label, SettingKind.Info) =>
            ValueArea.Children.Add(ValueText(value));
    }
}
