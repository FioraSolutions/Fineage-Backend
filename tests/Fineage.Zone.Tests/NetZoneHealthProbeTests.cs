using Fineage.Net.Contract;
using Fineage.Net.Host;
using Xunit;

namespace Fineage.Zone.Tests;

[Collection(nameof(NetLoopbackWireCollection))]
[Trait("Category", "Integration")]
public sealed class NetZoneHealthProbeTests
{
    static uint ProbeHelloFlags =>
        ProtocolCapabilities.FeatureSession
        | ProtocolCapabilities.FeatureWorldPresence
        | ProtocolCapabilities.FeaturePing
        | ProtocolCapabilities.FeatureZoneHealthProbe;

    [Fact]
    public async Task Hello_without_probe_flag_allows_normal_zone_auth()
    {
        using var timeout = NetTestDeadline.Exchange();
        await using var host = await NetZoneHost.StartAsync();
        await using var session = await host.ConnectAsync();
        await session.HelloAsync(timeout.Token);
        await session.AuthAsync("legacy", "LegacyHero", timeout.Token);
    }

    [Fact]
    public async Task HelloAck_probe_disconnects_without_creating_a_player_session()
    {
        using var timeout = NetTestDeadline.Exchange();
        await using var host = await NetZoneHost.StartAsync();
        Assert.Equal(0, host.World.OnlinePlayerCount);

        await using var session = await host.ConnectAsync();
        await session.SendAsync(
            NetOpcode.Hello,
            NetCodec.EncodeHello(new HelloMsg { ClientName = "health-probe", FeatureFlags = ProbeHelloFlags }),
            timeout.Token);
        PacketEnvelope ack = await session.ReceiveAsync(timeout.Token);
        Assert.Equal(NetOpcode.HelloAck, ack.Opcode);
        Assert.True((NetCodec.DecodeHelloAck(ack.Payload).FeatureFlags & ProtocolCapabilities.FeatureZoneHealthProbe) != 0);

        await session.DisconnectAsync();
        Assert.Equal(0, host.World.OnlinePlayerCount);
    }

    [Fact]
    public async Task Health_probe_may_ping_before_auth_without_reject()
    {
        using var timeout = NetTestDeadline.Exchange();
        await using var host = await NetZoneHost.StartAsync();
        await using var session = await host.ConnectAsync();

        PacketEnvelope helloAck = await session.ExchangeAsync(
            NetOpcode.Hello,
            NetCodec.EncodeHello(new HelloMsg { ClientName = "health-probe", FeatureFlags = ProbeHelloFlags }),
            timeout.Token);
        Assert.Equal(NetOpcode.HelloAck, helloAck.Opcode);

        const uint nonce = 91;
        PacketEnvelope pong = await session.ExchangeAsync(
            NetOpcode.Ping,
            NetCodec.EncodePing(new PingMsg { Nonce = nonce, ClientTimestamp = 42 }),
            timeout.Token);
        Assert.Equal(NetOpcode.Pong, pong.Opcode);
        var decoded = NetCodec.DecodePong(pong.Payload);
        Assert.Equal(nonce, decoded.Nonce);

        await session.DisconnectAsync();
        Assert.Equal(0, host.World.OnlinePlayerCount);
    }

    [Fact]
    public async Task Health_probe_rejects_zone_auth_with_health_probe_only()
    {
        using var timeout = NetTestDeadline.Exchange();
        await using var host = await NetZoneHost.StartAsync();
        await using var session = await host.ConnectAsync();

        PacketEnvelope helloAck = await session.ExchangeAsync(
            NetOpcode.Hello,
            NetCodec.EncodeHello(new HelloMsg { ClientName = "health-probe", FeatureFlags = ProbeHelloFlags }),
            timeout.Token);
        Assert.Equal(NetOpcode.HelloAck, helloAck.Opcode);

        string code = await session.RefusalCodeAsync(
            NetOpcode.ZoneAuth,
            NetCodec.EncodeZoneAuth(new ZoneAuthMsg { Account = "probe", Token = "not-a-token" }),
            timeout.Token);
        Assert.Equal("health_probe_only", code);

        await session.DisconnectAsync();
        Assert.Equal(0, host.World.OnlinePlayerCount);
    }
}