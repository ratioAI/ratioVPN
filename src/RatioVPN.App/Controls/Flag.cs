using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RatioVPN.Core.Countries;

namespace RatioVPN.App;

/// <summary>
/// Flagge zu einem Ländercode aus Assets/Flags. Bilder statt Emoji, weil Windows Flaggen-Emoji nur als
/// Buchstabenpaar zeigt. Unbekannter Code: leere Fläche.
/// </summary>
public sealed class Flag : Image
{
    private const double DefaultWidth = 22;

    public static readonly DependencyProperty CodeProperty = DependencyProperty.Register(
        nameof(Code), typeof(string), typeof(Flag), new PropertyMetadata("", OnCodeChanged));

    public string Code { get => (string)GetValue(CodeProperty); set => SetValue(CodeProperty, value); }

    private static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    // Größe als Standardwert statt lokalem Wert, damit Stile wie SmallFlag sie überschreiben können.
    static Flag()
    {
        WidthProperty.OverrideMetadata(typeof(Flag), new FrameworkPropertyMetadata(DefaultWidth));
        HeightProperty.OverrideMetadata(typeof(Flag), new FrameworkPropertyMetadata(DefaultWidth * 3 / 4));
    }

    public Flag() => RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);

    private static void OnCodeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((Flag)d).Source = Load(e.NewValue as string);

    /// <summary>Flaggenbild, einmal geladen und eingefroren; null bei unbekanntem Code.</summary>
    private static ImageSource? Load(string? code)
    {
        if (!CountryNames.IsValid(code)) return null;
        if (Cache.TryGetValue(code!, out var cached)) return cached;
        ImageSource? image = null;
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri($"pack://application:,,,/RatioVPN;component/Assets/Flags/{code!.ToLowerInvariant()}.png");
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.EndInit();
            bitmap.Freeze();
            image = bitmap;
        }
        catch (IOException ex) { App.Log($"Flagge {code}: {ex.Message}"); }
        Cache[code!] = image;
        return image;
    }
}
