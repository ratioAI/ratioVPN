using System;
using System.Threading.Tasks;
using RatioConsole.Core.Updates;

namespace RatioConsole.App.Services.Demo;

/// <summary>Feste Update-Lage für Vorschau und „--demo“: Version 0.2.0 ist verfügbar, Laden geht ohne Netz.</summary>
public sealed class DemoUpdates : IUpdateService
{
    private const int FullPercent = 100;

    public UpdateState State { get; private set; } = UpdateState.Available;
    public ConsoleVersion CurrentVersion { get; } = ConsoleVersion.Of(typeof(DemoUpdates).Assembly);
    public ConsoleVersion? AvailableVersion { get; } = ConsoleVersion.Parse("0.2.0");
    public bool CanInstall => State == UpdateState.Available;
    public string? Problem => null;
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
        DownloadPercent = FullPercent;
        State = UpdateState.ReadyAfterRestart;
        Changed?.Invoke();
        return Task.CompletedTask;
    }
}
