namespace RatioVPN.Core.Bridge;

/// <summary>
/// Eine Verbindung von Ratio Console über die Pipe: hält ihre Proxy-Freigaben und ob sie Ereignisse will. Zeilen gehen in
/// der Reihenfolge hinaus, in der sie entstehen, damit sich Antworten und Ereignisse nicht überholen.
/// </summary>
public sealed class BridgeSession
{
    private readonly Func<string, Task> _sendLine;
    private readonly Action<string>? _log;
    private readonly object _sendLock = new();
    private Task _sending = Task.CompletedTask;
    private volatile bool _isBroken;

    internal BridgeSession(Func<string, Task> sendLine, Action<string>? log)
    {
        _sendLine = sendLine;
        _log = log;
    }

    /// <summary>Freigaben je Proxy-Port (Anzahl der assign ohne release). Geschützt durch die Sperre des BridgeService.</summary>
    internal Dictionary<int, int> Leases { get; } = new();

    internal bool IsSubscribed { get; set; }

    internal bool IsClosed { get; set; }

    /// <summary>Hängt die Zeile an die Sendereihe; die Aufgabe endet, wenn sie geschrieben ist, und wirft nie.</summary>
    internal Task SendAsync(string line)
    {
        lock (_sendLock)
        {
            _sending = SendAfterAsync(_sending, line);
            return _sending;
        }
    }

    private async Task SendAfterAsync(Task previous, string line)
    {
        await previous.ConfigureAwait(false);
        if (_isBroken) return;
        try
        {
            await _sendLine(line).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Die Gegenseite ist weg; weitere Zeilen wären vergeblich. Schließen muss der Pipe-Server die Sitzung.
            _isBroken = true;
            _log?.Invoke($"Ratio Console: Senden fehlgeschlagen: {ex.Message}");
        }
    }
}
