using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace RatioConsole.App.Controls;

/// <summary>
/// Hintergrund der Bühne: Tinte mit zwei weichen Lichtflecken. Dazu das Bild der gewählten Kachel,
/// stark unscharf und mit 35 % Deckkraft, das bei jedem Wechsel in 300 ms überblendet.
/// </summary>
public sealed class AmbientBackground : Grid
{
    public const double ImageOpacity = 0.35;
    public static readonly Duration FadeDuration = TimeSpan.FromMilliseconds(300);
    /// <summary>Kleines Bild reicht: Es wird ohnehin unscharf, und das spart Speicher und Zeit.</summary>
    private const int DecodeWidth = 480;

    private readonly Image _front = CreateLayer();
    private readonly Image _back = CreateLayer();
    private readonly Border _tint = new() { Opacity = 0 };
    private string? _currentKey;

    public AmbientBackground()
    {
        SetResourceReference(BackgroundProperty, "InkBrush");
        Children.Add(Glow(Color.FromArgb(0x2E, 0x5B, 0x5F, 0xEF), new Point(0.08, 0.0), 0.75));
        Children.Add(Glow(Color.FromArgb(0x1A, 0x19, 0xC3, 0xA6), new Point(0.95, 1.0), 0.65));
        Children.Add(_tint);
        Children.Add(_back);
        Children.Add(_front);
        // Unten dunkler, damit Reihen und Hinweise auf jedem Bild lesbar bleiben.
        Children.Add(new Border
        {
            Background = new LinearGradientBrush(
                new GradientStopCollection { new(Color.FromArgb(0, 9, 11, 16), 0.0), new(Color.FromArgb(0xD9, 9, 11, 16), 0.62), new(Color.FromArgb(0xF2, 9, 11, 16), 1.0) },
                new Point(0, 0), new Point(0, 1)),
        });
    }

    /// <summary>Ohne Überblenden (Vorschaubilder).</summary>
    public bool Instant { get; set; }

    /// <summary>Zeigt ein Bild oder, ohne Bild, einen Farbschleier aus dem erzeugten Cover.</summary>
    public async void Show(string? imagePath, string? seed)
    {
        string key = imagePath ?? "seed:" + seed;
        if (key == _currentKey) return;
        _currentKey = key;

        ImageSource? image = string.IsNullOrEmpty(imagePath) ? null : await Task.Run(() => Load(imagePath));
        if (_currentKey != key) return;

        _back.Source = _front.Source;
        _back.Opacity = _front.Opacity;
        _front.Source = image;
        _front.Opacity = 0;
        Fade(_front, image is null ? 0 : ImageOpacity);
        Fade(_back, 0);

        if (image is null && !string.IsNullOrEmpty(seed))
        {
            var (from, to) = CoverArt.ColorsFor(seed);
            _tint.Background = new RadialGradientBrush(Color.FromArgb(0x55, from.R, from.G, from.B), Color.FromArgb(0, to.R, to.G, to.B))
            {
                Center = new Point(0.7, 0.2),
                GradientOrigin = new Point(0.7, 0.2),
                RadiusX = 0.8,
                RadiusY = 0.9,
            };
            Fade(_tint, 1);
        }
        else
        {
            Fade(_tint, 0);
        }
    }

    private void Fade(UIElement element, double to)
    {
        if (Instant)
        {
            element.BeginAnimation(OpacityProperty, null);
            element.Opacity = to;
            return;
        }
        element.BeginAnimation(OpacityProperty, new DoubleAnimation(to, FadeDuration));
    }

    private static Image CreateLayer() => new()
    {
        Stretch = Stretch.UniformToFill,
        Opacity = 0,
        Effect = new BlurEffect { Radius = 60, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance },
        Margin = new Thickness(-80),
    };

    private static Border Glow(Color color, Point center, double radius) => new()
    {
        Background = new RadialGradientBrush(color, Color.FromArgb(0, color.R, color.G, color.B))
        {
            Center = center,
            GradientOrigin = center,
            RadiusX = radius,
            RadiusY = radius * 1.4,
        },
    };

    private static ImageSource? Load(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri(path, UriKind.Absolute);
            bitmap.DecodePixelWidth = DecodeWidth;
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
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
