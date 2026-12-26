using Fineage.Net.Contract;
using Fineage.Net.Host;
using Xunit;
using HelloMsg = Fineage.Net.Contract.HelloMsg;
using HandoffMsg = Fineage.Net.Contract.HandoffMsg;
using PingMsg = Fineage.Net.Contract.PingMsg;
using SelectCharacterMsg = Fineage.Net.Contract.SelectCharacterMsg;

namespace Fineage.Zone.Tests;

/// <summary>
/// Restart → character lobby → select → <b>new</b> TCP connection handoff (#2915).
/// </summary>
[Collection(nameof(NetLoopbackWireCollection))]
[Trait("Category", "Integration")]
public sealed class RestartHandoffNewSocketTests
{
    int _wireSequence = 20_000;

    static uint PingHelloFlags =>
        ProtocolCapabilities.FeatureSession
        | ProtocolCapabilities.FeatureWorldPresence
        | ProtocolCapabilities.FeaturePing;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    /// <param name="closeOldSocketBeforeNewZoneAuthCompletes">
    /// When true, lobby socket closes after <c>ZoneAuth</c> is sent but before <c>ZoneAuthResult</c>.
    /// When false, lobby socket closes after <c>ZoneAuthResult</c> succeeds but before <c>EnterWorld</c>.
    /// </param>
    public async Task Restart_select_handoff_on_new_socket_survives_old_socket_close_ordering(
        bool closeOldSocketBeforeNewZoneAuthCompletes)
    {
        using var ct = NetTestDeadline.Exchange();
        await using var host = await NetZoneHost.StartAsync();
        const string account = "handoff2915";
        const string hero = "HandHero";

        await using var lobbySocket = await host.ConnectAsync();
        await lobbySocket.HelloAsync(ct.Token);
        await lobbySocket.AuthAsync(account, hero, ct.Token);
        await lobbySocket.EnterWorldAsync(ct.Token);
        int charId = host.Store.FindByName(account, hero)!.Id;
        Assert.Equal(1, host.World.OnlinePlayerCount);

        await lobbySocket.SendAsync(NetOpcode.RequestRestart, [], ct.Token);
        Assert.True(NetCodec.DecodeRestartResponse((await lobbySocket.ExpectAsync(NetOpcode.RestartResponse, ct.Token)).Payload).Ok);
        await lobbySocket.ExpectAsync(NetOpcode.CharacterRoster, ct.Token);
        Assert.Equal(0, host.World.OnlinePlayerCount);

        var select = NetCodec.EncodeSelectCharacter(new SelectCharacterMsg { CharacterId = charId });
        var handoffFrame = await lobbySocket.ExchangeAsync(NetOpcode.SelectCharacter, select, ct.Token);
        Assert.Equal(NetOpcode.Handoff, handoffFrame.Opcode);
        HandoffMsg handoff = NetCodec.DecodeHandoff(handoffFrame.Payload);

        await using var playSocket = await host.ConnectAsync();
        await HelloWithPingAsync(playSocket, ct.Token);

        await playSocket.SendAsync(
            NetOpcode.ZoneAuth,
            NetCodec.EncodeZoneAuth(new ZoneAuthMsg { Account = account, Token = handoff.Token }),
            ct.Token);

        if (closeOldSocketBeforeNewZoneAuthCompletes)
            await lobbySocket.DisconnectAsync();
        else
            Assert.False(lobbySocket.TransportClosed);

        PacketEnvelope authResult = await playSocket.ExpectAsync(NetOpcode.ZoneAuthResult, ct.Token);
        Assert.True(NetCodec.DecodeZoneAuthResult(authResult.Payload).Ok);

        if (!closeOldSocketBeforeNewZoneAuthCompletes)
            await lobbySocket.DisconnectAsync();

        await playSocket.EnterWorldAsync(ct.Token);
        Assert.Equal(hero, playSocket.EnteredName);
        Assert.Equal(1, host.World.OnlinePlayerCount);
        Assert.True(host.IsRegistered((int)playSocket.EnteredEntityValue));

        await Task.Delay(200, ct.Token);
        Assert.False(playSocket.TransportClosed);

        await SendPingOnly(playSocket, 99, 1, ct.Token);
        PacketEnvelope pong = await playSocket.ExpectAsync(NetOpcode.Pong, ct.Token);
        Assert.Equal(99u, NetCodec.DecodePong(pong.Payload).Nonce);
    }

    [Fact]
    public async Task Handoff_token_survives_lobby_socket_closed_before_new_connection_opens()
    {
        using var ct = NetTestDeadline.Exchange();
        await using var host = await NetZoneHost.StartAsync();
        const string account = "handoffEarly";
        const string hero = "EarlyHero";

        HandoffMsg handoff = await IssueRestartHandoffThenCloseLobbyAsync(host, account, hero, ct.Token);

        await Task.Delay(150, ct.Token);

        await using var playSocket = await host.ConnectAsync();
        await playSocket.HelloAsync(ct.Token);
        await playSocket.AuthWithTicketAsync(account, handoff.Token, ct.Token);
        await playSocket.EnterWorldAsync(ct.Token);
        Assert.Equal(hero, playSocket.EnteredName);
        Assert.Equal(1, host.World.OnlinePlayerCount);
    }

    static async Task<HandoffMsg> IssueRestartHandoffThenCloseLobbyAsync(
        NetZoneHost host,
        string account,
        string hero,
        CancellationToken ct)
    {
        await using var lobbySocket = await host.ConnectAsync();
        await lobbySocket.HelloAsync(ct);
        await lobbySocket.AuthAsync(account, hero, ct);
        await lobbySocket.EnterWorldAsync(ct);
        int charId = host.Store.FindByName(account, hero)!.Id;

        await lobbySocket.SendAsync(NetOpcode.RequestRestart, [], ct);
        Assert.True(NetCodec.DecodeRestartResponse((await lobbySocket.ExpectAsync(NetOpcode.RestartResponse, ct)).Payload).Ok);
        await lobbySocket.ExpectAsync(NetOpcode.CharacterRoster, ct);

        var select = NetCodec.EncodeSelectCharacter(new SelectCharacterMsg { CharacterId = charId });
        var handoffFrame = await lobbySocket.ExchangeAsync(NetOpcode.SelectCharacter, select, ct);
        Assert.Equal(NetOpcode.Handoff, handoffFrame.Opcode);
        HandoffMsg handoff = NetCodec.DecodeHandoff(handoffFrame.Payload);

        await lobbySocket.DisconnectAsync();
        return handoff;
    }

    [Fact]
    public async Task Post_restart_lobby_accepts_ping_and_short_idle_disconnects_without_lobby_traffic()
    {
        using var ct = NetTestDeadline.Exchange();
        await using var host = await NetZoneHost.StartAsync(idleSeconds: 2);
        await using var session = await host.ConnectAsync();
        await HelloWithPingAsync(session, ct.Token);
        await session.AuthAsync("lobbyping", "PingHero", ct.Token);
        await session.EnterWorldAsync(ct.Token);

        await session.SendAsync(NetOpcode.RequestRestart, [], ct.Token);
        Assert.True(NetCodec.DecodeRestartResponse((await session.ExpectAsync(NetOpcode.RestartResponse, ct.Token)).Payload).Ok);
        await session.ExpectAsync(NetOpcode.CharacterRoster, ct.Token);

        await SendPingOnly(session, 7, 42, ct.Token);
        PacketEnvelope pong = await session.ExpectAsync(NetOpcode.Pong, ct.Token);
        Assert.Equal(7u, NetCodec.DecodePong(pong.Payload).Nonce);

        await Task.Delay(800, ct.Token);
        Assert.False(session.TransportClosed);

        for (int i = 0; i < 35 && !session.TransportClosed; i++)
        {
            await TrySendPingOnly(session, (uint)i, i, ct.Token);
            await Task.Delay(100, ct.Token);
        }

        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(6);
        while (DateTimeOffset.UtcNow < deadline && !session.TransportClosed)
            await Task.Delay(50, ct.Token);

        Assert.True(session.TransportClosed, "lobby should still idle out when only Ping is sent (Ping does not reset the watchdog)");
    }

    [Fact]
    public async Task Post_restart_lobby_stays_connected_on_lobby_opcode_idle_reset()
    {
        using var ct = NetTestDeadline.Exchange();
        await using var host = await NetZoneHost.StartAsync(idleSeconds: 2);
        await using var session = await host.ConnectAsync();
        await session.HelloAsync(ct.Token);
        await session.AuthAsync("lobbyidle", "IdleHero", ct.Token);
        await session.EnterWorldAsync(ct.Token);

        await session.SendAsync(NetOpcode.RequestRestart, [], ct.Token);
        Assert.True(NetCodec.DecodeRestartResponse((await session.ExpectAsync(NetOpcode.RestartResponse, ct.Token)).Payload).Ok);
        await session.ExpectAsync(NetOpcode.CharacterRoster, ct.Token);

        for (int i = 0; i < 5; i++)
        {
            await Task.Delay(900, ct.Token);
            Assert.False(session.TransportClosed);
            await session.SendAsync(NetOpcode.ListCharacters, [], ct.Token);
            _ = await session.ExpectAsync(NetOpcode.CharacterRoster, ct.Token);
        }

        Assert.False(session.TransportClosed);
    }

    async Task TrySendPingOnly(NetZoneSession session, uint nonce, long clientTimestamp, CancellationToken ct)
    {
        if (session.TransportClosed)
            return;
        try
        {
            await SendPingOnly(session, nonce, clientTimestamp, ct).ConfigureAwait(false);
        }
        catch (IOException)
        {
        }
    }

    Task SendPingOnly(NetZoneSession session, uint nonce, long clientTimestamp, CancellationToken ct) =>
        NetFraming.WriteAsync(
            session.Stream,
            new PacketEnvelope
            {
                Opcode = NetOpcode.Ping,
                RequestSequence = unchecked((uint)Interlocked.Increment(ref _wireSequence)),
                Payload = NetCodec.EncodePing(new PingMsg { Nonce = nonce, ClientTimestamp = clientTimestamp })
            },
            ct);

    static async Task HelloWithPingAsync(NetZoneSession session, CancellationToken ct)
    {
        PacketEnvelope ack = await session.ExchangeAsync(
            NetOpcode.Hello,
            NetCodec.EncodeHello(new HelloMsg { ClientName = "restart-handoff", FeatureFlags = PingHelloFlags }),
            ct);
        Assert.Equal(NetOpcode.HelloAck, ack.Opcode);
        Assert.True((NetCodec.DecodeHelloAck(ack.Payload).FeatureFlags & ProtocolCapabilities.FeaturePing) != 0);
    }
}