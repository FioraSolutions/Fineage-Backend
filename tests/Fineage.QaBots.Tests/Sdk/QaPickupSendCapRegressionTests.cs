using Fineage.LoadTest.Bot;
using Fineage.LoadTest.Models;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.QaBots.Motors;
using Fineage.QaBots.Sdk;
using Fineage.QaBots.Tests.Motors;
using Fineage.QaBots.Tests.Supervisor;
using Xunit;

namespace Fineage.QaBots.Tests.Sdk;

public sealed class QaPickupSendCapRegressionTests
{
    [Fact]
    public async Task Single_loot_slice_never_sends_more_than_two_pickup_packets_per_item()
    {
        var time = new FakeTimeProvider();
        var ignore = new QaGroundLootIgnore();
        var proto = new SimulatedMotorProtocol(time, ignore) { StuckGroundLoot = true };
        proto.SetPosition(-71080, 258580, -3104);
        proto.AddGroundLootAt(1_161_990, -71073, 258582, -3104);
        var loot = new LootMotor(proto);

        for (int pass = 0; pass < 5; pass++)
            await loot.LootOwnDropsAsync(CancellationToken.None);

        Assert.Equal(QaGroundLootIgnore.MaxFailedPickupSendsBeforeBlacklist, proto.PickupSendTimes.Count);
        Assert.True(ignore.IsPickupBlocked(1_161_990, time));
    }

    [Fact]
    public async Task Repeated_loot_slices_on_same_item_stop_after_two_pickup_packets()
    {
        var time = new FakeTimeProvider();
        var ignore = new QaGroundLootIgnore();
        var proto = new SimulatedMotorProtocol(time, ignore) { StuckGroundLoot = true };
        proto.SetPosition(-71080, 258580, -3104);
        proto.AddGroundLootAt(1_161_990, -71073, 258582, -3104);
        var loot = new LootMotor(proto);

        for (int slice = 0; slice < 15; slice++)
        {
            if (proto.IsGroundLootIgnored(1_161_990))
                break;
            await loot.LootOwnDropsAsync(CancellationToken.None);
            time.Advance(TimeSpan.FromSeconds(2));
        }

        Assert.Equal(QaGroundLootIgnore.MaxFailedPickupSendsBeforeBlacklist, proto.PickupSendTimes.Count);
        Assert.True(ignore.IsPickupBlocked(1_161_990, time));
    }

    [Fact]
    public async Task SendPickupRequestAsync_allows_at_most_two_wire_pickup_packets_per_item()
    {
        var time = new FakeTimeProvider();
        var ignore = new QaGroundLootIgnore();
        int wirePickups = 0;
        var load = new LoadScenario { Name = "pickup-cap", BotCount = 1 };
        var bot = new FineageBotClient(load, 0, new BotStats(), new BotPeerDirectory())
        {
            TestZoneWriteSink = (opcode, _, _) =>
            {
                if (opcode == NetOpcode.PickupRequest)
                    wirePickups++;
                return Task.CompletedTask;
            },
        };
        var channel = new QaActionChannel(bot, new QaTraceRingBuffer(), ignore, time: time);
        const int itemId = 1_162_019;

        for (int i = 0; i < 10; i++)
        {
            bool sent = await channel.SendPickupRequestAsync(itemId, CancellationToken.None);
            time.Advance(QaPickupRequestPacer.MinSpacing);
            if (!sent && wirePickups >= QaGroundLootIgnore.MaxFailedPickupSendsBeforeBlacklist)
                break;
        }

        Assert.Equal(QaGroundLootIgnore.MaxFailedPickupSendsBeforeBlacklist, wirePickups);
        Assert.Equal(QaGroundLootIgnore.MaxFailedPickupSendsBeforeBlacklist, bot.SessionPickupGate.WireSendCount(itemId));
        Assert.True(ignore.IsPickupBlocked(itemId, time));
        Assert.True(bot.SessionPickupGate.IsBlocked(itemId, time.GetUtcNow()));
    }

    [Fact]
    public async Task Repeated_loot_slices_on_stuck_item_stop_at_two_pickup_packets_total()
    {
        var time = new FakeTimeProvider();
        var ignore = new QaGroundLootIgnore();
        var proto = new SimulatedMotorProtocol(time, ignore) { StuckGroundLoot = true };
        proto.SetPosition(-71080, 258580, -3104);
        proto.AddGroundLootAt(1_162_021, -71073, 258582, -3104);
        var loot = new LootMotor(proto);

        for (int slice = 0; slice < 12; slice++)
        {
            if (ignore.IsPickupBlocked(1_162_021, time))
                break;
            await loot.LootOwnDropsAsync(CancellationToken.None);
            time.Advance(TimeSpan.FromSeconds(2));
        }

        Assert.Equal(QaGroundLootIgnore.MaxFailedPickupSendsBeforeBlacklist, proto.PickupSendTimes.Count);
        Assert.True(ignore.IsPickupBlocked(1_162_021, time));
    }
}