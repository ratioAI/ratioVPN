using System;
using System.Collections;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using QRCoder;
using RatioConsole.App.Controls;
using RatioConsole.App.Pages.Home;
using RatioConsole.App.Services;
using RatioConsole.App.Shell;
using RatioConsole.Core.Input;

namespace RatioConsole.App.Pages;

/// <summary>
/// Kopplung der Handy-Tastatur: QR-Code mit Adresse und Einmal-Code, daneben der Code in großen Ziffern zum
/// Abtippen. Der QR-Code ist dunkel auf Weiß mit Ruhezone, weil viele Handykameras helle Codes auf Dunkel nicht lesen.
/// </summary>
public sealed class PhonePairingSheet : ConsoleSheet
{
    public const double SheetTop = 56;
    public const double QrTargetSize = 360;
    public const double QrRadius = 14;
    public const double TextGap = 64;
    public const double CodeFontSize = 96;
    public const double CodeTopGap = 12;
    public const double CodeBottomGap = 4;
    public const double HintBarRoom = 140;
    /// <summary>Die Ziffern stehen in zwei Dreiergruppen, das liest sich aus drei Metern leichter.</summary>
    private const int CodeGroupLength = 3;

    /// <summary>Läuft, sobald das Blatt verschwindet; dort verfällt der Code, der groß auf dem Fernseher stand.</summary>
    private readonly Action? _onHidden;

    public PhonePairingSheet(ConsoleContext context, string code, string address, Action? onHidden = null) : base(context)
    {
        _onHidden = onHidden;
        var qr = BuildQrCode(address + "?c=" + code);
        var text = BuildText(code, address);
        Grid.SetColumn(text, 1);

        var layout = new Grid { Margin = new Thickness(HomePage.SideMargin, SheetTop, HomePage.SideMargin, HintBarRoom) };
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        layout.Children.Add(qr);
        layout.Children.Add(text);

        var sheet = new Border
        {
            CornerRadius = new CornerRadius(OnScreenKeyboard.SurfaceRadius, OnScreenKeyboard.SurfaceRadius, 0, 0),
            Child = layout,
        };
        sheet.SetResourceReference(Border.BackgroundProperty, "SheetBrush");
        Content = sheet;
        Focusable = true;
        FocusVisualStyle = null;
    }

    public override IReadOnlyList<Hint> Hints { get; } = [new(UiAction.Back, "Schließen")];

    /// <summary>Das Blatt hat keine Knöpfe; es nimmt selbst den Fokus, damit der Sucher nicht an der Kachel dahinter hängt.</summary>
    public override void OnShown() => Focus();

    public override void OnHidden()
    {
        base.OnHidden();
        _onHidden?.Invoke();
    }

    private static StackPanel BuildText(string code, string address)
    {
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(TextGap, 0, 0, 0) };
        var title = new TextBlock { Text = "Handy als Tastatur" };
        title.SetResourceReference(StyleProperty, "Text.H1");
        panel.Children.Add(title);

        var digits = new TextBlock
        {
            Text = code.Length > CodeGroupLength ? code.Insert(CodeGroupLength, " ") : code,
            FontSize = CodeFontSize,
            FontWeight = FontWeights.Light,
            Margin = new Thickness(0, CodeTopGap, 0, CodeBottomGap),
        };
        digits.SetResourceReference(StyleProperty, "Text.Base");
        Typography.SetNumeralAlignment(digits, FontNumeralAlignment.Tabular);
        panel.Children.Add(digits);

        var link = new TextBlock { Text = address };
        link.SetResourceReference(StyleProperty, "Text.Small");
        panel.Children.Add(link);
        return panel;
    }

    /// <summary>Module als Rechtecke einer Geometrie; ganzzahlige Modulgröße hält die Kanten scharf.</summary>
    private static Border BuildQrCode(string payload)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.M);
        var matrix = data.ModuleMatrix;
        int size = matrix.Count;

        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            for (int y = 0; y < size; y++) AddDarkRuns(context, matrix[y], y);
        }
        geometry.Freeze();

        var modules = new Path { Data = geometry };
        modules.SetResourceReference(Shape.FillProperty, "InkBrush");
        RenderOptions.SetEdgeMode(modules, EdgeMode.Aliased);
        double modulePx = Math.Max(1, Math.Floor(QrTargetSize / size));
        var canvas = new Canvas { Width = size, Height = size, LayoutTransform = new ScaleTransform(modulePx, modulePx) };
        canvas.Children.Add(modules);
        return new Border
        {
            Background = Brushes.White,
            CornerRadius = new CornerRadius(QrRadius),
            VerticalAlignment = VerticalAlignment.Center,
            Child = canvas,
        };
    }

    /// <summary>Zusammenhängende dunkle Module einer Zeile werden ein Rechteck; das spart Tausende Einzelteile.</summary>
    private static void AddDarkRuns(StreamGeometryContext context, BitArray row, int y)
    {
        int x = 0;
        while (x < row.Length)
        {
            if (!row[x])
            {
                x++;
                continue;
            }
            int start = x;
            while (x < row.Length && row[x]) x++;
            context.BeginFigure(new Point(start, y), isFilled: true, isClosed: true);
            context.PolyLineTo([new Point(x, y), new Point(x, y + 1), new Point(start, y + 1)], isStroked: false, isSmoothJoin: false);
        }
    }
}
