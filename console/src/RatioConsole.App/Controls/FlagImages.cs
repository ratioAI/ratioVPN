using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RatioConsole.App.Controls;

/// <summary>Flaggen aus Assets/Flags (von Ratio VPN). Bilder statt Emoji, weil Windows Flaggen-Emoji nur als Buchstaben zeigt.</summary>
public static class FlagImages
{
    private static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <returns>Flagge oder null bei unbekanntem Code.</returns>
    public static ImageSource? For(string? countryCode)
    {
        if (countryCode is not { Length: 2 } || !char.IsAsciiLetter(countryCode[0]) || !char.IsAsciiLetter(countryCode[1])) return null;
        if (Cache.TryGetValue(countryCode, out var cached)) return cached;
        ImageSource? image = null;
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri($"pack://application:,,,/RatioConsole;component/Assets/Flags/{countryCode.ToLowerInvariant()}.png");
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.EndInit();
            bitmap.Freeze();
            image = bitmap;
        }
        catch (IOException)
        {
            // Unbekannter Code ohne Bild: Chip zeigt dann nur die Buchstaben.
        }
        Cache[countryCode] = image;
        return image;
    }
}
