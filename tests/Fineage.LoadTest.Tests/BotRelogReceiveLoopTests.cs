using System.Net;
using System.Net.Sockets;
using Fineage.LoadTest.Bot;
using Fineage.LoadTest.Models;
using Fineage.Net.Contract;
using Xunit;

namespace Fineage.LoadTest.Tests;

/// <summary>
/// #1422: a relog retires the prior zone transport epoch before replacing sockets so a slow receive loop cannot
/// answer party invites on a fresh handshake (in-world opcodes in Connected state → <c>protocol_state</c>).
/// </summary>
public sealed class BotRelogReceiveLoopTests
{
    [Fact]
    public async Task Stopping_zone_receive_retires_transport_and_waits_for_the_loop()
    {
        var stats = new BotStats { BotId = 0 };
        await using var bot = new FineageBotClient(MinimalScenario(), 0, stats, new BotPeerDirectory());

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var accept = listener.AcceptTcpClientAsync();

        await bot.ConnectZoneForTestAsync(IPAddress.Loopback.ToString(), port, CancellationToken.None);
        Assert.Equal(0, bot.ZoneTransportEpoch);

        using var serverSide = await accept;
        await bot.StopZoneReceiveLoopForTestAsync();

        Assert.True(bot.ZoneTransportEpoch >= 1);
        listener.Stop();
    }

    [Fact]
    public async Task Party_answer_uses_stale_transport_epoch_without_writing()
    {
        var stats = new BotStats { BotId = 0 };
        await using var bot = new FineageBotClient(MinimalScenario(), 0, stats, new BotPeerDirectory());

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var accept = listener.AcceptTcpClientAsync();

        await bot.ConnectZoneForTestAsync(IPAddress.Loopback.ToString(), port, CancellationToken.None);
        int staleEpoch = bot.ZoneTransportEpoch;
        using var serverSide = await accept;

        await bot.StopZoneReceiveLoopForTestAsync();
        Assert.NotEqual(staleEpoch, bot.ZoneTransportEpoch);

        int readable = serverSide.Available;
        var payload = NetCodec.EncodePartyAskJoin(new PartyAskJoinNetMsg { RequestorObjectId = 42 });
        await bot.MaybeAcceptPartyInviteAsync(NetOpcode.PartyAskJoin, payload, staleEpoch);
        Assert.Equal(readable, serverSide.Available);

        listener.Stop();
    }

    static LoadScenario MinimalScenario() => new()
    {
        Name = "bot-relog-loop",
        BotCount = 1,
        AccountPrefix = "loadbot",
        Password = HandoffTestSecrets.LoadTestPassword,
        LoginHost = IPAddress.Loopback.ToString(),
        LoginPort = 9,
        GatekeeperTravelShare = 0
    };
}