namespace RatioConsole.Core.Vpn;

public enum VpnSignalKind
{
    PipeConnected,
    PipeLost,
    /// <summary>Statusantwort; At ist die Zeit der Anfrage, Proxies die offenen Proxys laut Status.</summary>
    Status,
    Event,
    /// <summary>Fehlercode von Ratio VPN, z. B. „disabled“.</summary>
    Error,
}

/// <summary>
/// Eine Nachricht von Ratio VPN für die Browser-Sperre. Anders als Changed kommt sie auch ohne Änderung, weil die
/// Sperre daran misst, ob der Status noch frisch ist.
/// </summary>
public sealed record VpnSignal(
    VpnSignalKind Kind,
    DateTimeOffset At,
    VpnSnapshot? Snapshot = null,
    BridgeEvent? Event = null,
    string? Error = null,
    IReadOnlyList<BridgeProxy>? Proxies = null)
{
    public static VpnSignal Connected(DateTimeOffset at) => new(VpnSignalKind.PipeConnected, at);

    public static VpnSignal Lost(DateTimeOffset at) => new(VpnSignalKind.PipeLost, at);

    /// <param name="proxies">null, wenn der Absender keine Proxys kennt (Demo); dann wird keine Zuteilung geprüft.</param>
    public static VpnSignal ForStatus(VpnSnapshot snapshot, DateTimeOffset requestedAt, IReadOnlyList<BridgeProxy>? proxies = null) =>
        new(VpnSignalKind.Status, requestedAt, Snapshot: snapshot, Proxies: proxies);

    public static VpnSignal ForEvent(BridgeEvent ev, DateTimeOffset at) => new(VpnSignalKind.Event, at, Event: ev);

    public static VpnSignal ForError(string error, DateTimeOffset at) => new(VpnSignalKind.Error, at, Error: error);
}
