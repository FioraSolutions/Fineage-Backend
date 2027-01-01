using Fineage.LoadTest.Bot;
using Fineage.LoadTest.Models;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.QaBots.Sdk;
using Fineage.QaBots.Tests.Supervisor;
using Xunit;

namespace Fineage.QaBots.Tests.Brain;

public sealed class AutonomousLootIgnoreSliceTests
{
    [Fact]
    public void Two_failed_loot_slices_skip_unlootable_1161898_then_priority_pick_is_empty()
    {
        const int itemId = 1_161_898;
        var time = new FakeTimeProvider();
        var ignore = new QaGroundLootIgnore();
        var load = new LoadScenario { Name = "loot-slice", BotCount = 1 };
        var bot = new FineageBotClient(load, 0, new BotStats(), new BotPeerDirectory());
        var at = time.GetUtcNow();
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

        var channel = new QaActionChannel(bot, new QaTraceRingBuffer(), ignore, time: time);
        Assert.Equal(itemId, channel.PickNearestLootTarget(350));

        Assert.True(ignore.TryRegisterPickupSend(itemId, time, out _));
        channel.RecordFailedGroundLoot(itemId);
        time.Advance(TimeSpan.FromSeconds(4));
        Assert.Equal(itemId, channel.PickNearestLootTarget(350));

        Assert.True(ignore.TryRegisterPickupSend(itemId, time, out _));
        channel.RecordFailedGroundLoot(itemId);
        Assert.Null(channel.PickNearestLootTarget(350));
        time.Advance(TimeSpan.FromSeconds(30));
        Assert.Null(channel.PickNearestLootTarget(350));
        Assert.True(ignore.IsIgnored(itemId, time));
        Assert.True(ignore.IsPositionIgnored(-71384, 258304, -3104, time));
    }

    [Fact]
    public void Failed_loot_object_is_ignored_for_next_slice_priority_pick()
    {
        const int itemId = 1_161_898;
        var time = new FakeTimeProvider();
        var ignore = new QaGroundLootIgnore();
        var load = new LoadScenario { Name = "loot-slice", BotCount = 1 };
        var bot = new FineageBotClient(load, 0, new BotStats(), new BotPeerDirectory());
        var channel = new QaActionChannel(bot, new QaTraceRingBuffer(), ignore, time: time);

        Assert.True(ignore.TryRegisterPickupSend(itemId, time, out _));
        channel.RecordFailedGroundLoot(itemId);
        time.Advance(TimeSpan.FromSeconds(4));
        Assert.False(ignore.IsIgnored(itemId, time));

        Assert.True(ignore.TryRegisterPickupSend(itemId, time, out _));
        channel.RecordFailedGroundLoot(itemId);
        Assert.Null(channel.PickNearestLootTarget(500));
        Assert.True(ignore.IsIgnored(itemId, time));

        time.Advance(TimeSpan.FromSeconds(30));
        Assert.True(ignore.IsIgnored(itemId, time));
    }

    [Fact]
    public void Failed_loot_position_bucket_is_ignored_across_calls()
    {
        var time = new FakeTimeProvider();
        var ignore = new QaGroundLootIgnore();
        ignore.IgnorePosition(-71384, 258304, -3104, time);
        time.Advance(TimeSpan.FromSeconds(4));
        Assert.True(ignore.IsPositionIgnored(-71384, 258304, -3104, time));
    }
}