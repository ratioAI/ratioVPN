using System.Linq;
using RatioVPN.Core.L10n;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace RatioVPN.App.Pages;

public partial class TipsPage : UserControl
{
    public TipsPage() => InitializeComponent();

    private TipsViewModel? Tips => (DataContext as MainViewModel)?.Tips;

    /// <summary>Land angeklickt: Auswahl der Programme, die darüber gehen sollen.</summary>
    private void OnCountryClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: TipCountry country } button || Tips is not { } tips || !country.Available) return;
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
        var programs = tips.Programs;
        if (programs.Count == 0)
            menu.Items.Add(new MenuItem { Header = L.T("tips.noPrograms"), IsEnabled = false });
        foreach (var p in programs.OrderBy(p => p.Name))
        {
            var item = new MenuItem
            {
                Header = L.T("tips.sendVia", p.Name, country.Name),
                Icon = new Flag { Code = country.Code, Width = 18, Height = 13.5 },
            };
            item.Click += (_, _) => tips.Send(p, country.Code);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void OnSourceClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TipSource source }) TipsViewModel.Open(source.Url);
    }
}
