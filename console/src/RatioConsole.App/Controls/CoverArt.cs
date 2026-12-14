using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace RatioConsole.App.Controls;

/// <summary>
/// Erzeugtes Cover für Einträge ohne Bild: Verlauf aus einem von acht Farbpaaren, gewählt nach dem Titel,
/// ein angeschnittener Ring als Struktur und der Titel unten links. Gleicher Titel ergibt immer dasselbe Cover.
/// </summary>
public sealed class CoverArt : FrameworkElement
{
    private static readonly (Color From, Color To)[] Palette =
    [
        (Rgb(0x5B5FEF), Rgb(0x23266B)),
        (Rgb(0x19C3A6), Rgb(0x0C4F57)),
        (Rgb(0xFF5D6C), Rgb(0x5E1B45)),
        (Rgb(0xFFB547), Rgb(0x7A3410)),
        (Rgb(0x3DDC97), Rgb(0x11524F)),
        (Rgb(0x8E6CFF), Rgb(0x2E1C60)),
        (Rgb(0x4FA3FF), Rgb(0x14346A)),
        (Rgb(0xE86AD0), Rgb(0x421A52)),
    ];

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(CoverArt), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SeedProperty = DependencyProperty.Register(
        nameof(Seed), typeof(string), typeof(CoverArt), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(CoverArt), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }

    /// <summary>Bestimmt die Farben; leer = Titel.</summary>
    public string Seed { get => (string)GetValue(SeedProperty); set => SetValue(SeedProperty, value); }

    /// <summary>Kleines Symbol oben links, z. B. die Quelle.</summary>
    public string Glyph { get => (string)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }

    /// <summary>Farbpaar zu einem Text; auch für das Umgebungslicht von Einträgen ohne Bild.</summary>
    public static (Color From, Color To) ColorsFor(string seed) => Palette[StableHash(seed) % Palette.Length];

    protected override void OnRender(DrawingContext dc)
    {
        var size = RenderSize;
        if (size.Width <= 0 || size.Height <= 0) return;
        string seed = string.IsNullOrEmpty(Seed) ? Title ?? "" : Seed;
        int hash = StableHash(seed);
        var (from, to) = Palette[hash % Palette.Length];

        var rect = new Rect(size);
        dc.DrawRectangle(new LinearGradientBrush(from, to, new Point(0, 0), new Point(1, 1)), null, rect);
        DrawRing(dc, size, hash);
        DrawGlyph(dc);
        DrawTitle(dc, size);
    }

    private static void DrawRing(DrawingContext dc, Size size, int hash)
    {
        double radius = Math.Max(size.Width, size.Height) * (0.45 + (hash >> 8) % 20 / 100.0);
        var center = new Point(size.Width * (0.7 + (hash >> 4) % 30 / 100.0), size.Height * (0.15 + (hash >> 12) % 25 / 100.0));
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)), Math.Max(10, size.Width / 9));
        dc.PushClip(new RectangleGeometry(new Rect(size)));
        dc.DrawEllipse(null, pen, center, radius, radius);
        dc.Pop();
    }

    private void DrawGlyph(DrawingContext dc)
    {
        if (string.IsNullOrEmpty(Glyph)) return;
        var text = Format(Glyph, (FontFamily)FindResource("IconFont"), 20, FontWeights.Normal, Color.FromArgb(190, 255, 255, 255));
        dc.DrawText(text, new Point(16, 16));
    }

    private void DrawTitle(DrawingContext dc, Size size)
    {
        if (string.IsNullOrWhiteSpace(Title)) return;
        double fontSize = size.Width < 220 ? 24 : 30;
        var text = Format(Title, (FontFamily)FindResource("UiFont"), fontSize, FontWeights.SemiBold, Colors.White);
        text.MaxTextWidth = Math.Max(1, size.Width - 32);
        text.MaxLineCount = 3;
        text.Trimming = TextTrimming.CharacterEllipsis;
        dc.DrawText(text, new Point(16, size.Height - 16 - text.Height));
    }

    private FormattedText Format(string value, FontFamily family, double size, FontWeight weight, Color color) =>
        new(value, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(family, FontStyles.Normal, weight, FontStretches.Normal), size, new SolidColorBrush(color),
            VisualTreeHelper.GetDpi(this).PixelsPerDip);

    /// <summary>FNV-1a: string.GetHashCode ist pro Prozess zufällig, die Farben sollen aber gleich bleiben.</summary>
    private static int StableHash(string value)
    {
        uint hash = 2166136261;
        foreach (char c in value)
        {
            hash ^= c;
            hash *= 16777619;
        }
        return (int)(hash & 0x7FFFFFFF);
    }

    private static Color Rgb(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
}
