using System.Windows;
using System.Windows.Controls.Primitives;

namespace RatioVPN.App;

/// <summary>Info-Symbol, das seinen Text erst nach einem Klick zeigt. Aussehen: Stil für InfoTip in App.xaml.</summary>
public sealed class InfoTip : ToggleButton
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(InfoTip), new PropertyMetadata(""));

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
}
