using System;
using System.Threading.Tasks;
using System.Windows.Threading;
using RatioConsole.App.Shell;
using RatioConsole.App.Theme;
using RatioConsole.App.Windows;

namespace RatioConsole.App.Services;

/// <summary>
/// Meldet einmal pro Abfrage, wenn Windows nach Adminrechten fragt. Die Abfrage läuft auf dem sicheren Desktop, wo der
/// Controller nichts ausrichtet; ohne Hinweis sähe die Konsole aus, als hinge sie.
/// </summary>
public sealed class ConsentWatcher
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(1);

    private readonly INavigator _navigator;
    private readonly DispatcherTimer _timer;
    private bool _wasPromptOpen;
    private bool _isChecking;

    public ConsentWatcher(INavigator navigator)
    {
        _navigator = navigator;
        _timer = new DispatcherTimer { Interval = CheckInterval };
        _timer.Tick += OnTick;
    }

    public void Start() => _timer.Start();

    private async void OnTick(object? sender, EventArgs e)
    {
        if (_isChecking) return;
        _isChecking = true;
        try
        {
            bool isOpen = await Task.Run(ProcessSnapshot.IsConsentPromptOpen);
            if (isOpen && !_wasPromptOpen)
                _navigator.ShowToast("Windows fragt nach Adminrechten – bitte mit Tastatur bestätigen", Icons.Lock, ToastKind.Warning);
            _wasPromptOpen = isOpen;
        }
        finally
        {
            _isChecking = false;
        }
    }
}
