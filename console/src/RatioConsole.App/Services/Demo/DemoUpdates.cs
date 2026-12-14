using System;
using System.Threading.Tasks;
using RatioConsole.Core.Updates;

namespace RatioConsole.App.Services.Demo;

/// <summary>Feste Update-Lage für Vorschau und „--demo“: Version 0.2.0 ist verfügbar, Laden geht ohne Netz.</summary>
public sealed class DemoUpdates : IUpdateService
{
    public UpdateState State { get; private set; } = UpdateState.Available;
    public ConsoleVersion CurrentVersion { get; } = ConsoleVersion.Of(typeof(DemoUpdates).Assembly);
    public ConsoleVersion? AvailableVersion { get; } = ConsoleVersion.Parse("0.2.0");
    public bool CanInstall { get; private set; } = true;
    public string? Problem { get; private set; }
    public int DownloadPercent { get; private set; }

    public event Action? Changed;

    public Task CheckAsync()
    {
        Changed?.Invoke();
        return Task.CompletedTask;
    }

    public Task DownloadAsync()
    {
        if (!CanInstall) return Task.CompletedTask;
        CanInstall = false;
        DownloadPercent = 100;
        State = UpdateState.ReadyAfterRestart;
        Changed?.Invoke();
        return Task.CompletedTask;
    }

    /// <summary>Für Vorschaubilder anderer Zustände, z. B. ein Update ohne Signatur.</summary>
    public void Simulate(UpdateState state, string? problem = null, bool canInstall = false, int downloadPercent = 0)
    {
        State = state;
        Problem = problem;
        CanInstall = canInstall;
        DownloadPercent = downloadPercent;
        Changed?.Invoke();
    }
}
