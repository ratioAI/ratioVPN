using System.Windows;
using System.Windows.Controls;
using RatioConsole.App.Theme;
using RatioConsole.Core.Browser;

namespace RatioConsole.App.Browser;

/// <summary>
/// Platzhalter für eine Seite auf der Bühne: in Vorschau und Demo statt WebView2, sonst solange ein Blatt über dem
/// Browser liegt, weil das WebView als eigenes Fenster das Blatt verdecken würde.
/// </summary>
internal sealed class PageSurface : Border
{
    public const double ContentPadding = 64;
    public const double BlockHeight = 28;
    public const double BlockGap = 20;
    public const double BlockRadius = 8;
    public const double HostIconSize = 20;
    private static readonly double[] BlockWidths = [1100, 980, 1240, 720];

    private readonly TextBlock _title = new();
    private readonly TextBlock _host = new() { Margin = new Thickness(12, 0, 0, 0) };

    public PageSurface()
    {
        SetResourceReference(BackgroundProperty, "SurfaceBrush");
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        var globe = new TextBlock { Text = Icons.Globe };
        globe.SetResourceReference(StyleProperty, "Text.Icon");
        globe.FontSize = HostIconSize;
        globe.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        header.Children.Add(globe);
        _host.SetResourceReference(StyleProperty, "Text.Small");
        header.Children.Add(_host);

        var content = new StackPanel { Margin = new Thickness(ContentPadding) };
        content.Children.Add(header);
        _title.SetResourceReference(StyleProperty, "Text.H1");
        _title.Margin = new Thickness(0, 16, 0, 40);
        content.Children.Add(_title);
        foreach (double width in BlockWidths)
        {
            var block = new Border
            {
                Width = width,
                Height = BlockHeight,
                CornerRadius = new CornerRadius(BlockRadius),
                Margin = new Thickness(0, 0, 0, BlockGap),
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            block.SetResourceReference(BackgroundProperty, "SurfaceHighBrush");
            content.Children.Add(block);
        }
        Child = content;
        ClipToBounds = true;
    }

    public void Show(BrowserTab tab)
    {
        _title.Text = tab.Title;
        _host.Text = tab.Url is null ? "" : TabList.TitleFor(tab.Url);
    }
}
