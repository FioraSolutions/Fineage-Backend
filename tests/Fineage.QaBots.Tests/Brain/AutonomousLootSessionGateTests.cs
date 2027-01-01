using Fineage.LoadTest.Bot;
using Fineage.LoadTest.Models;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.QaBots.Sdk;
using Fineage.QaBots.Tests.Supervisor;
using Xunit;

namespace Fineage.QaBots.Tests.Brain;

public sealed class AutonomousLootSessionGateTests
{
    [Fact]
    public async Task Session_wire_blocked_item_is_skipped_by_pick_nearest_on_next_tick()
    {
        const int itemId = 1_162_030;
        var time = new FakeTimeProvider();
        var ignore = new QaGroundLootIgnore();
        var load = new LoadScenario { Name = "loot-gate", BotCount = 1 };
        var bot = new FineageBotClient(load, 0, new BotStats(), new BotPeerDirectory());
        SeedGroundItem(bot, itemId, time.GetUtcNow());

        var channel = new QaActionChannel(bot, new QaTraceRingBuffer(), ignore, time: time);
        Assert.Equal(itemId, channel.PickNearestLootTarget(350));

        Assert.True(bot.SessionPickupGate.TryAllowSend(itemId, time.GetUtcNow(), out _));
        Assert.True(bot.SessionPickupGate.TryAllowSend(itemId, time.GetUtcNow(), out _));
        Assert.True(bot.IsSessionPickupBlocked(itemId, time.GetUtcNow()));

        Assert.Null(channel.PickNearestLootTarget(350));
        Assert.True(channel.IsLootPickupBlocked(itemId));
        Assert.True(ignore.IsPickupBlocked(itemId, time));
    }

    static void SeedGroundItem(FineageBotClient bot, int itemId, DateTimeOffset at)
    {
        const ulong self = 100;
        bot.ObservationLog.Record(
            NetOpcode.EntitySpawn,
            NetCodec.EncodeEntitySpawn(
                new EntitySpawnMsg
                {
                    EntityValue = self,
                    EntityGeneration = 1,
                    IsSelf = true,
                    Kind = EntityKindNet.Player,
                    X = -71384,
                    Y = 258304,
                    Z = -3104,
                    MaxHp = 100,
                    CurHp = 100,
                }),
            at);
        bot.ObservationLog.Record(
            NetOpcode.DropItem,
            NetCodec.EncodeDropItem(
                new DropItemNetMsg
                {
                    EntityValue = (ulong)itemId,
                    EntityGeneration = 1,
                    ItemId = 57,
                    X = -71384,
                    Y = 258304,
                    Z = -3104,
                }),
            at);
    }
}