using System.Buffers.Binary;
using System.Net;
using RatioVPN.Core.Dns;
using RatioVPN.Core.WireGuard;

namespace RatioVPN.Core.Bridge;

/// <summary>Verbindet den <see cref="BridgeHost"/> mit dem VpnController und der Automatik (Länder, Bereitschaft, Ausfälle).</summary>
public sealed class VpnBridgeController : IBridgeController
{
    private const int IPv4Length = 4;

    private readonly VpnController _controller;
    private readonly AutoPilot _autoPilot;

    public VpnBridgeController(VpnController controller, AutoPilot autoPilot)
    {
        _controller = controller;
        _autoPilot = autoPilot;
    }

    public bool BridgeEnabled => _controller.Settings.ConsoleBridgeEnabled;

    public bool KillSwitch
    {
        get => _controller.KillSwitch;
        set => _controller.KillSwitch = value;
    }

    public event Action? Changed
    {
        add => _controller.Changed += value;
        remove => _controller.Changed -= value;
    }

    public IReadOnlyList<BridgeTunnel> ReadTunnels()
    {
        var book = _autoPilot.Countries;
        return _controller.Tunnels.Select(t => new BridgeTunnel(
            t.Id, t.Name, book.EffectiveCountry(t.Id), book.IsConfirmed(t.Id), _controller.IsEnabled(t.Id), t.IsRunning, t.State,
            _autoPilot.IsReady(t.Id), _controller.IsTunnelInUse(t.Id), _autoPilot.FailuresLast24h(t.Id), PublicIpOf(t.Id),
            DnsServerOf(t.Config))).ToList();
    }

    public void Connect(string tunnelId)
    {
        if (_controller.IsEnabled(tunnelId)) _controller.StartTunnelIfEnabled(tunnelId);
        else _controller.SetTunnelEnabled(tunnelId, true);
    }

    public bool AddPortRule(byte protocol, ushort port, string tunnelId) => _controller.AddPortRule(protocol, port, tunnelId);

    public void RemovePortRule(byte protocol, ushort port) => _controller.RemovePortRule(protocol, port);

    private string? PublicIpOf(string tunnelId)
    {
        var ip = _controller.Settings.Tunnels.FirstOrDefault(e => e.Id == tunnelId)?.LastPublicIp;
        return string.IsNullOrEmpty(ip) ? null : ip;
    }

    private static IPAddress? DnsServerOf(WgConfig config)
    {
        if (DnsRoute.ServerFor(config) is not uint server) return null;
        var bytes = new byte[IPv4Length];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, server);
        return new IPAddress(bytes);
    }
}
