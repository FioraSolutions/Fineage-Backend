using Fineage.Net.Contract;
using Fineage.Net.Host;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Zone Ping/Pong keepalive (#2898 / #2897).</summary>
[Collection(nameof(NetLoopbackWireCollection))]
[Trait("Category", "Integration")]
public sealed class NetZonePingTests
{
    /// <summary>Avoid colliding with the session handshake's low <see cref="PacketEnvelope.RequestSequence"/> values.</summary>
    int _wireSequence = 10_000;

    static uint PingHelloFlags =>
        ProtocolCapabilities.FeatureSession
        | ProtocolCapabilities.FeatureWorldPresence
        | ProtocolCapabilities.FeaturePing;

    [Fact]
    public async Task HelloAck_advertises_FeaturePing_when_client_negotiates_it()
    {
        using var ct = NetTestDeadline.Exchange();
        await using var host = await NetZoneHost.StartAsync();
        await using var session = await host.ConnectAsync();

        PacketEnvelope ack = await session.ExchangeAsync(
            NetOpcode.Hello,
            NetCodec.EncodeHello(new HelloMsg { ClientName = "ping-hello", FeatureFlags = PingHelloFlags }),
            ct.Token);
        Assert.Equal(NetOpcode.HelloAck, ack.Opcode);
        HelloAckMsg decoded = NetCodec.DecodeHelloAck(ack.Payload);
        Assert.True((decoded.FeatureFlags & ProtocolCapabilities.FeaturePing) != 0);
    }

    [Fact]
    public async Task Ping_is_echoed_as_Pong_with_nonce_and_timestamp()
    {
        using var ct = NetTestDeadline.Exchange();
        await using var host = await NetZoneHost.StartAsync();
        await using var session = await host.ConnectAsync();
        await HelloWithPingAsync(session, ct.Token);
        await session.AuthAsync("ping1", "PingOne", ct.Token);
        await session.EnterWorldAsync(ct.Token);

        const uint nonce = 0xDEAD_BEEF;
        const long ts = 1_731_000_000_456;
        await SendPingOnly(session, nonce, ts, ct.Token);

        PacketEnvelope pong = await session.ExpectAsync(NetOpcode.Pong, ct.Token);
        PongMsg echo = NetCodec.DecodePong(pong.Payload);
        Assert.Equal(nonce, echo.Nonce);
        Assert.Equal(ts, echo.ClientTimestamp);
    }

    [Fact]
    public async Task Ping_burst_beyond_cap_is_dropped_without_disconnect_or_game_rate_limit()
    {
        using var ct = NetTestDeadline.Exchange();
        await using var host = await NetZoneHost.StartAsync(maxMessagesPerSecond: 2);
        await using var session = await host.ConnectAsync();
        await HelloWithPingAsync(session, ct.Token);
        await session.AuthAsync("pingburst", "Burst", ct.Token);
        await session.EnterWorldAsync(ct.Token);

        for (int i = 0; i < 30; i++)
            await SendPingOnly(session, (uint)i, i, ct.Token);

        int pongs = 0;
        var collect = System.Diagnostics.Stopwatch.StartNew();
        while (collect.Elapsed < TimeSpan.FromSeconds(3))
        {
            using var slice = CancellationTokenSource.CreateLinkedTokenSource(ct.Token);
            slice.CancelAfter(250);
            try
            {
                PacketEnvelope frame = await session.ReceiveAsync(slice.Token);
                if (frame.Opcode == NetOpcode.Reject)
                    Assert.Fail($"unexpected reject: {NetCodec.DecodeReject(frame.Payload).Code}");
                if (frame.Opcode == NetOpcode.Pong)
                    pongs++;
            }
            catch (OperationCanceledException) when (slice.IsCancellationRequested)
            {
                if (pongs > 0)
                    break;
            }
        }

        Assert.InRange(pongs, 1, PingRateGate.DefaultMaxPerSecond);

        Assert.False(session.TransportClosed);

        await Task.Delay(1100, ct.Token);

        await SendOpcodeOnly(session, NetOpcode.FriendListRequest, Array.Empty<byte>(), ct.Token);
        await SendOpcodeOnly(session, NetOpcode.FriendListRequest, Array.Empty<byte>(), ct.Token);
        await SendOpcodeOnly(session, NetOpcode.FriendListRequest, Array.Empty<byte>(), ct.Token);
        PacketEnvelope reject = await session.ExpectAsync(NetOpcode.Reject, ct.Token);
        Assert.Equal("rate_limit", NetCodec.DecodeReject(reject.Payload).Code);
    }

    [Fact]
    public async Task Ping_alone_does_not_reset_the_gameplay_idle_timeout()
    {
        using var ct = NetTestDeadline.Exchange();
        await using var host = await NetZoneHost.StartAsync(idleSeconds: 1);
        await using var session = await host.ConnectAsync();
        await HelloWithPingAsync(session, ct.Token);
        await session.AuthAsync("pingidle", "Idle", ct.Token);
        await session.EnterWorldAsync(ct.Token);

        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(8);
        while (DateTimeOffset.UtcNow < deadline && !session.TransportClosed)
        {
            await SendPingOnly(session, 1, 42, ct.Token);
            await Task.Delay(100, ct.Token);
        }

        Assert.True(session.TransportClosed, "connection should close on gameplay idle even while Ping keeps sending");
    }

    [Fact]
    public async Task Gameplay_traffic_resets_idle_so_ping_only_after_that_still_times_out()
    {
        using var ct = NetTestDeadline.Exchange();
        await using var host = await NetZoneHost.StartAsync(idleSeconds: 2);
        await using var session = await host.ConnectAsync();
        await HelloWithPingAsync(session, ct.Token);
        await session.AuthAsync("pingidle2", "Idle2", ct.Token);
        await session.EnterWorldAsync(ct.Token);

        await SendOpcodeOnly(
            session,
            NetOpcode.ValidatePosition,
            NetCodec.EncodeValidatePosition(new ValidatePositionMsg()),
            ct.Token);

        await Task.Delay(1200, ct.Token);
        Assert.False(session.TransportClosed);

        for (int i = 0; i < 30 && !session.TransportClosed; i++)
        {
            await SendPingOnly(session, (uint)i, i, ct.Token);
            await Task.Delay(100, ct.Token);
        }

        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(6);
        while (DateTimeOffset.UtcNow < deadline && !session.TransportClosed)
            await Task.Delay(50, ct.Token);

        Assert.True(session.TransportClosed);
    }

    Task SendPingOnly(NetZoneSession session, uint nonce, long clientTimestamp, CancellationToken ct) =>
        SendOpcodeOnly(session, NetOpcode.Ping, NetCodec.EncodePing(new PingMsg { Nonce = nonce, ClientTimestamp = clientTimestamp }), ct);

    Task SendOpcodeOnly(NetZoneSession session, ushort opcode, byte[] payload, CancellationToken ct) =>
        NetFraming.WriteAsync(
            session.Stream,
            new PacketEnvelope { Opcode = opcode, RequestSequence = unchecked((uint)Interlocked.Increment(ref _wireSequence)), Payload = payload },
            ct);

    static async Task HelloWithPingAsync(NetZoneSession session, CancellationToken ct)
    {
        PacketEnvelope ack = await session.ExchangeAsync(
            NetOpcode.Hello,
            NetCodec.EncodeHello(new HelloMsg { ClientName = "zone-ping", FeatureFlags = PingHelloFlags }),
            ct);
        Assert.Equal(NetOpcode.HelloAck, ack.Opcode);
    }
}