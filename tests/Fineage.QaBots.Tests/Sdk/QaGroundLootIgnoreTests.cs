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

        ignore.Ignore(9001, TimeSpan.FromSeconds(60), time);
        Assert.True(ignore.IsIgnored(9001, time));

        time.Advance(TimeSpan.FromSeconds(59));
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
}