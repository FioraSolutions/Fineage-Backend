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

        Task? receiveLoop = bot.ZoneReceiveLoopTask;
        Assert.NotNull(receiveLoop);
        using var serverSide = await accept;
        await bot.StopZoneReceiveLoopForTestAsync();

        Assert.True(bot.ZoneTransportEpoch >= 1);
        Assert.True(receiveLoop.IsCompleted);
        listener.Stop();
    }

    [Fact]
    public async Task Stale_transport_epoch_writes_zero_frames_while_current_epoch_writes_one()
    {
        var stats = new BotStats { BotId = 0 };
        await using var bot = new FineageBotClient(MinimalScenario(), 0, stats, new BotPeerDirectory());

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var accept1 = listener.AcceptTcpClientAsync();
        await bot.ConnectZoneForTestAsync(IPAddress.Loopback.ToString(), port, CancellationToken.None);
        int staleEpoch = bot.ZoneTransportEpoch;
        using var server1 = await accept1;

        await bot.StopZoneReceiveLoopForTestAsync();

        var accept2 = listener.AcceptTcpClientAsync();
        await bot.ConnectZoneForTestAsync(IPAddress.Loopback.ToString(), port, CancellationToken.None);
        int currentEpoch = bot.ZoneTransportEpoch;
        Assert.NotEqual(staleEpoch, currentEpoch);
        using var server2 = await accept2;
        int readableBefore = server2.Available;

        byte[] hello = NetCodec.EncodeHello(new Fineage.Net.Contract.HelloMsg { ClientName = "epoch-test" });
        await bot.WriteZoneFrameForTestAsync(NetOpcode.Hello, hello, staleEpoch, CancellationToken.None);
        Assert.Equal(readableBefore, server2.Available);

        await bot.WriteZoneFrameForTestAsync(NetOpcode.Hello, hello, currentEpoch, CancellationToken.None);
        for (int i = 0; i < 50 && server2.Available == readableBefore; i++)
            await Task.Delay(10);
        Assert.True(server2.Available > readableBefore);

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