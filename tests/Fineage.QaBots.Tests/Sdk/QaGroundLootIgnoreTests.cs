using Fineage.LoadTest.Bot;
using Fineage.LoadTest.Models;
using Fineage.QaBots.Motors;
using Fineage.QaBots.Sdk;
using Fineage.QaBots.Tests.Motors;
using Fineage.QaBots.Tests.Supervisor;
using Xunit;

namespace Fineage.QaBots.Tests.Sdk;

public sealed class QaGroundLootIgnoreTests
{
    [Fact]
    public void Ignored_items_stay_skipped_until_ttl_expires()
    {
        var time = new FakeTimeProvider();
        var ignore = new QaGroundLootIgnore();

        ignore.Ignore(9001, QaGroundLootIgnore.DefaultIgnoreTtl, time);
        Assert.True(ignore.IsIgnored(9001, time));

        time.Advance(TimeSpan.FromSeconds(119));
        Assert.True(ignore.IsIgnored(9001, time));

        time.Advance(TimeSpan.FromSeconds(2));
        Assert.False(ignore.IsIgnored(9001, time));
    }

    [Fact]
    public async Task Loot_motor_cross_call_skips_recently_ignored_ground_item()
    {
        var time = new FakeTimeProvider();
        var proto = new SimulatedMotorProtocol(time) { RejectAllPickups = true };
        proto.AddGroundLoot(8001);
        var loot = new LootMotor(proto);

        int first = await loot.LootOwnDropsAsync(CancellationToken.None);
        Assert.Equal(0, first);
        Assert.True(proto.IsGroundLootIgnored(8001));
        int pickupsAfterFirst = proto.PickupSendTimes.Count;

        int second = await loot.LootOwnDropsAsync(CancellationToken.None);
        Assert.Equal(0, second);
        Assert.Equal(pickupsAfterFirst, proto.PickupSendTimes.Count);
    }

    [Fact]
    public void Two_pickup_sends_without_gain_blacklist_for_ten_minutes()
    {
        var time = new FakeTimeProvider();
        var ignore = new QaGroundLootIgnore();
        Assert.True(ignore.TryRegisterPickupSend(1161901, time, out _, -71384, 258304, -3104));
        ignore.CompletePickupWithoutGain(1161901, time, -71384, 258304, -3104);
        Assert.True(ignore.TryRegisterPickupSend(1161901, time, out _, -71384, 258304, -3104));
        ignore.CompletePickupWithoutGain(1161901, time, -71384, 258304, -3104);
        Assert.True(ignore.IsIgnored(1161901, time));
        Assert.True(ignore.IsPositionIgnored(-71384, 258304, -3104, time));
        time.Advance(TimeSpan.FromMinutes(9));
        Assert.True(ignore.IsIgnored(1161901, time));
    }

    [Fact]
    public void Channel_and_motor_protocol_share_one_ignore_store()
    {
        var ignore = new QaGroundLootIgnore();
        var time = new FakeTimeProvider();
        var load = new LoadScenario { Name = "loot", BotCount = 1 };
        var bot = new FineageBotClient(load, 0, new BotStats(), new BotPeerDirectory());
        var channel = new QaActionChannel(bot, new QaTraceRingBuffer(), ignore, time: time);
        Assert.True(ignore.TryRegisterPickupSend(8801, time, out _));
        channel.RecordFailedGroundLoot(8801);
        Assert.True(ignore.TryRegisterPickupSend(8801, time, out _));
        channel.RecordFailedGroundLoot(8801);

        Assert.True(ignore.IsIgnored(8801, time));
        Assert.True(channel.Motors.Protocol.IsGroundLootIgnored(8801));
    }
}