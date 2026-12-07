using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RatioVPN.Core.L10n;

namespace RatioVPN.App.Pages;

public partial class TunnelsPage : UserControl
{
    public TunnelsPage() => InitializeComponent();

    private void OnImport(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.T("tunnels.pickTitle"),
            Filter = L.T("tunnels.pickFilter") + " (*.conf)|*.conf|" + L.T("common.allFiles") + " (*.*)|*.*",
            Multiselect = true,
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) == true) PageHelpers.Vm(this)?.ImportFiles(dlg.FileNames);
    }

    private void OnNameKeyDown(object sender, KeyEventArgs e) => PageHelpers.CommitOnEnter(sender, e);
}
