using RatioConsole.Core.Vpn;

namespace RatioConsole.Tests.Vpn;

public class BrowserGateTests
{
    private const int Port = 51234;
    private static readonly DateTimeOffset T0 = new(2026, 12, 14, 20, 0, 0, TimeSpan.Zero);

    private static VpnSnapshot Snapshot(VpnState state, string country = "DE") => new(state, country, "185.107.56.12");

    private static DateTimeOffset At(double seconds) => T0.AddSeconds(seconds);

    /// <summary>Pipe verbunden, Status „verbunden“, Proxy zugeteilt: der Browser ist offen.</summary>
    private static BrowserGate OpenGate()
    {
        var gate = new BrowserGate("DE");
        gate.PipeConnected(At(0));
        gate.Status(Snapshot(VpnState.Connected), At(0));
        gate.LeaseGranted(Port, At(0), hasServer: true);
        Assert.True(gate.State.IsOpen);
        return gate;
    }

    [Fact]
    public void Gate_OpensOnlyWhenConnected()
    {
        var gate = new BrowserGate("DE");
        Assert.Equal(new GateState(false, null, BrowserGate.ReasonNotRunning), gate.State);

        gate.PipeConnected(At(0));
        Assert.Equal(BrowserGate.ReasonConnecting, gate.State.Reason);

        gate.Status(Snapshot(VpnState.Connecting), At(0.1));
        gate.LeaseGranted(Port, At(0.1), hasServer: true);
        Assert.Equal(new GateState(false, Port, BrowserGate.ReasonConnecting), gate.State);

        gate.Status(Snapshot(VpnState.Connected, "NL"), At(0.5));
        Assert.False(gate.State.IsOpen);

        gate.Status(Snapshot(VpnState.Connected), At(1));
        Assert.Equal(new GateState(true, Port, ""), gate.State);

        gate.LeaseLost();
        Assert.Equal(new GateState(false, null, BrowserGate.ReasonConnecting), gate.State);
    }

    [Fact]
    public void Gate_LocksWithin2sOfDownEvent()
    {
        var gate = OpenGate();

        gate.Event(BridgeEventKind.Down, At(0.6));
        Assert.Equal(new GateState(false, Port, BrowserGate.ReasonInterrupted), gate.State);

        // Ein Status, der vor dem Ereignis angefragt wurde, ist überholt und öffnet nicht wieder.
        gate.Status(Snapshot(VpnState.Connected), At(0.5));
        Assert.False(gate.State.IsOpen);

        gate.Event(BridgeEventKind.Up, At(1.2));
        Assert.False(gate.State.IsOpen);

        gate.Status(Snapshot(VpnState.Connected), At(1.5));
        Assert.True(gate.State.IsOpen);
    }

    [Fact]
    public void Gate_LocksWhenStatusStale()
    {
        var gate = OpenGate();

        gate.Tick(At(1.9));
        Assert.True(gate.State.IsOpen);

        gate.Tick(At(2.1));
        Assert.Equal(new GateState(false, Port, BrowserGate.ReasonInterrupted), gate.State);

        gate.Status(Snapshot(VpnState.Connected), At(2.2));
        Assert.True(gate.State.IsOpen);
    }

    [Fact]
    public void Gate_LocksWhenPipeDisconnects()
    {
        var gate = OpenGate();

        gate.PipeLost(At(0.3));
        Assert.Equal(new GateState(false, null, BrowserGate.ReasonNotRunning), gate.State);

        // Ratio VPN gibt die Proxys einer getrennten Sitzung frei: ohne neuen Proxy bleibt es zu.
        gate.PipeConnected(At(2));
        gate.Status(Snapshot(VpnState.Connected), At(2));
        Assert.Equal(new GateState(false, null, BrowserGate.ReasonConnecting), gate.State);

        gate.LeaseGranted(Port + 1, At(2), hasServer: true);
        Assert.Equal(new GateState(true, Port + 1, ""), gate.State);
    }

    [Fact]
    public void Gate_LocksOnBridgeDisabledError()
    {
        var gate = OpenGate();

        gate.Error(BridgeErrors.Disabled);
        Assert.Equal(new GateState(false, null, BrowserGate.ReasonNotAllowed), gate.State);

        gate.Status(Snapshot(VpnState.Connected), At(1));
        gate.LeaseGranted(Port, At(1), hasServer: true);
        Assert.True(gate.State.IsOpen);
    }

    [Fact]
    public void Gate_NamesTheCountryWithoutServer()
    {
        var gate = OpenGate();

        gate.Error(BridgeErrors.NoServer);
        Assert.Equal(new GateState(false, Port, BrowserGate.ReasonNoServer("DE")), gate.State);

        gate.Status(new VpnSnapshot(VpnState.Down, "DE", Problem: BridgeErrors.NoServer), At(1));
        Assert.Equal(BrowserGate.ReasonNoServer("DE"), gate.State.Reason);

        gate.Status(Snapshot(VpnState.Connected), At(2));
        Assert.True(gate.State.IsOpen);
    }

    [Fact]
    public void Gate_CountryChangeDropsLeaseAndStatus()
    {
        var gate = OpenGate();

        gate.SelectCountry("NL");
        Assert.Equal(new GateState(false, null, BrowserGate.ReasonConnecting), gate.State);
        Assert.Equal("NL", gate.Country);

        gate.Status(Snapshot(VpnState.Connected, "NL"), At(1));
        gate.LeaseGranted(Port + 7, At(1), hasServer: true);
        Assert.Equal(new GateState(true, Port + 7, ""), gate.State);
    }

    [Fact]
    public void Gate_WaitsForAServerWhenTheLeaseHasNone()
    {
        var gate = new BrowserGate("DE");
        gate.PipeConnected(At(0));
        gate.Status(Snapshot(VpnState.Connected), At(0));

        gate.LeaseGranted(Port, At(0.2), hasServer: false);
        Assert.Equal(new GateState(false, Port, BrowserGate.ReasonConnecting), gate.State);

        // Angefragt vor der Zuteilung: weiß noch nichts vom Proxy.
        gate.Status(Snapshot(VpnState.Connected), At(0.1), Proxies(new BridgeProxy(Port, "DE", null, BridgeStates.Down)));
        Assert.False(gate.State.IsOpen);

        gate.Status(Snapshot(VpnState.Connecting), At(1), Proxies(new BridgeProxy(Port, "DE", null, BridgeStates.Down)));
        Assert.False(gate.State.IsOpen);

        gate.Status(Snapshot(VpnState.Connected), At(2), Proxies(new BridgeProxy(Port, "DE", "1", BridgeStates.Connected)));
        Assert.Equal(new GateState(true, Port, ""), gate.State);
    }

    [Fact]
    public void Gate_DropsTheLeaseWhenRatioVpnClosedTheProxy()
    {
        var gate = OpenGate();

        // Angefragt, bevor die Zuteilung ankam: der Proxy darf darin noch fehlen.
        gate.Status(Snapshot(VpnState.Connected), At(0), Proxies());
        Assert.True(gate.HasLease);

        gate.Status(Snapshot(VpnState.Connected), At(1), Proxies(new BridgeProxy(Port, "DE", "1", BridgeStates.Connected)));
        Assert.True(gate.State.IsOpen);

        gate.Status(Snapshot(VpnState.Connected), At(1.5), Proxies(new BridgeProxy(Port, "NL", "3", BridgeStates.Connected)));
        Assert.False(gate.HasLease);
        Assert.Equal(new GateState(false, null, BrowserGate.ReasonConnecting), gate.State);

        gate.LeaseGranted(Port + 1, At(1.6), hasServer: true);
        Assert.Equal(new GateState(true, Port + 1, ""), gate.State);
    }

    [Fact]
    public void Gate_KeepsTheLeaseWithoutProxyList()
    {
        var gate = OpenGate();

        gate.Status(Snapshot(VpnState.Connected), At(1));

        Assert.True(gate.HasLease);
        Assert.True(gate.State.IsOpen);
    }

    private static IReadOnlyList<BridgeProxy> Proxies(params BridgeProxy[] proxies) => proxies;
}
