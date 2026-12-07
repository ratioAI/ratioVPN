using System.Windows;
using System.Windows.Controls;
using RatioVPN.Core.L10n;

namespace RatioVPN.App.Pages;

public partial class ProgramsPage : UserControl
{
    public ProgramsPage() => InitializeComponent();

    private void OnAddProgram(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.T("programs.pickTitle"),
            Filter = L.T("programs.pickFilter") + " (*.exe)|*.exe",
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) == true) PageHelpers.Vm(this)?.AddProgramManually(dlg.FileName);
    }
}
