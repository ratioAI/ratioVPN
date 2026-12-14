using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace RatioConsole.App.Shell;

/// <summary>Löst das fokussierte Element so aus, als wäre es angeklickt worden (inklusive Command).</summary>
public static class UiInvoke
{
    public static bool Activate(IInputElement? element)
    {
        switch (element)
        {
            case Button button when button.IsEnabled:
                ((IInvokeProvider)new ButtonAutomationPeer(button)).Invoke();
                return true;
            case ToggleButton toggle when toggle.IsEnabled:
                toggle.IsChecked = !(toggle.IsChecked ?? false);
                return true;
            default:
                return false;
        }
    }
}
