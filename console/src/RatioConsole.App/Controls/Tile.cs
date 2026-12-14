using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RatioConsole.App.Controls;

public enum TileShape
{
    /// <summary>Spielcover 2:3 in den Reihen des Startbildschirms.</summary>
    Portrait,
    /// <summary>Spielcover im Raster der Bibliothek.</summary>
    Grid,
    /// <summary>Streaming, 16:9.</summary>
    Landscape,
    /// <summary>Web-Schnellkacheln, kleiner 16:9.</summary>
    Wide,
    /// <summary>System-Kacheln mit Symbol.</summary>
    Square,
}

public enum TileKind
{
    Painted,
    Image,
    Icon,
    Brand,
}

/// <summary>
/// Kachel für Spiele, Streaming, Web und System. Zeigt ein Bild, ein erzeugtes Cover, ein Symbol oder einen
/// Schriftzug auf Markenfarbe. Bestätigen löst Click aus; der Sucher markiert den Fokus.
/// </summary>
public sealed class Tile : Button
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(Tile), new PropertyMetadata(""));
    public static readonly DependencyProperty SubtitleProperty = DependencyProperty.Register(nameof(Subtitle), typeof(string), typeof(Tile), new PropertyMetadata(""));
    public static readonly DependencyProperty SeedProperty = DependencyProperty.Register(nameof(Seed), typeof(string), typeof(Tile), new PropertyMetadata(""));
    public static readonly DependencyProperty SourceGlyphProperty = DependencyProperty.Register(nameof(SourceGlyph), typeof(string), typeof(Tile), new PropertyMetadata(""));
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(nameof(Glyph), typeof(string), typeof(Tile), new PropertyMetadata("", OnLookChanged));
    public static readonly DependencyProperty BrandBrushProperty = DependencyProperty.Register(nameof(BrandBrush), typeof(Brush), typeof(Tile), new PropertyMetadata(null, OnLookChanged));
    public static readonly DependencyProperty ImageProperty = DependencyProperty.Register(nameof(Image), typeof(ImageSource), typeof(Tile), new PropertyMetadata(null, OnLookChanged));
    public static readonly DependencyProperty ImagePathProperty = DependencyProperty.Register(nameof(ImagePath), typeof(string), typeof(Tile), new PropertyMetadata(null, OnImagePathChanged));
    public static readonly DependencyProperty ShapeProperty = DependencyProperty.Register(nameof(Shape), typeof(TileShape), typeof(Tile), new PropertyMetadata(TileShape.Portrait, OnShapeChanged));
    public static readonly DependencyProperty BadgeProperty = DependencyProperty.Register(nameof(Badge), typeof(string), typeof(Tile), new PropertyMetadata(""));

    private static readonly DependencyPropertyKey KindKey = DependencyProperty.RegisterReadOnly(nameof(Kind), typeof(TileKind), typeof(Tile), new PropertyMetadata(TileKind.Painted));
    public static readonly DependencyProperty KindProperty = KindKey.DependencyProperty;

    public Tile()
    {
        ApplySize(TileShape.Portrait);
        Viewfinder.SetIsTarget(this, true);
    }

    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Subtitle { get => (string)GetValue(SubtitleProperty); set => SetValue(SubtitleProperty, value); }
    public string Seed { get => (string)GetValue(SeedProperty); set => SetValue(SeedProperty, value); }
    public string SourceGlyph { get => (string)GetValue(SourceGlyphProperty); set => SetValue(SourceGlyphProperty, value); }
    public string Glyph { get => (string)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public Brush? BrandBrush { get => (Brush?)GetValue(BrandBrushProperty); set => SetValue(BrandBrushProperty, value); }
    public ImageSource? Image { get => (ImageSource?)GetValue(ImageProperty); set => SetValue(ImageProperty, value); }
    public string? ImagePath { get => (string?)GetValue(ImagePathProperty); set => SetValue(ImagePathProperty, value); }
    public TileShape Shape { get => (TileShape)GetValue(ShapeProperty); set => SetValue(ShapeProperty, value); }
    /// <summary>Kleines Symbol oben rechts, z. B. der Stern für Favoriten.</summary>
    public string Badge { get => (string)GetValue(BadgeProperty); set => SetValue(BadgeProperty, value); }
    public TileKind Kind => (TileKind)GetValue(KindProperty);

    /// <summary>Breite und Höhe je Form in Entwurfspixeln (1920×1080).</summary>
    public static Size SizeOf(TileShape shape) => shape switch
    {
        TileShape.Portrait => new Size(200, 300),
        TileShape.Grid => new Size(180, 270),
        TileShape.Landscape => new Size(320, 180),
        TileShape.Wide => new Size(260, 146),
        _ => new Size(180, 180),
    };

    private static void OnShapeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((Tile)d).ApplySize((TileShape)e.NewValue);

    private void ApplySize(TileShape shape)
    {
        var size = SizeOf(shape);
        Width = size.Width;
        Height = size.Height;
    }

    private static void OnLookChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var tile = (Tile)d;
        var kind = tile.Image is not null ? TileKind.Image
            : tile.BrandBrush is not null ? TileKind.Brand
            : !string.IsNullOrEmpty(tile.Glyph) ? TileKind.Icon
            : TileKind.Painted;
        tile.SetValue(KindKey, kind);
    }

    private static async void OnImagePathChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var tile = (Tile)d;
        var path = e.NewValue as string;
        tile.Image = null;
        if (string.IsNullOrEmpty(path)) return;
        int decodeWidth = (int)(SizeOf(tile.Shape).Width * 1.5);
        var image = await Task.Run(() => LoadFrozen(path, decodeWidth));
        if (tile.ImagePath == path) tile.Image = image;
    }

    /// <summary>Lädt ein Bild im Hintergrund; ein kaputtes oder fehlendes Bild ergibt null (dann das erzeugte Cover).</summary>
    private static ImageSource? LoadFrozen(string path, int decodeWidth)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri(path, UriKind.Absolute);
            bitmap.DecodePixelWidth = decodeWidth;
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or FileFormatException)
        {
            return null;
        }
    }
}
