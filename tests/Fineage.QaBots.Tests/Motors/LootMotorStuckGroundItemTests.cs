using Fineage.QaBots.Motors;
using Fineage.QaBots.Sdk;
using Fineage.QaBots.Tests.Supervisor;
using Xunit;

namespace Fineage.QaBots.Tests.Motors;

public sealed class LootMotorStuckGroundItemTests
{
    [Fact]
    public async Task Unlootable_ground_item_blacklists_after_two_failed_pickups_and_stops_sending()
    {
        var time = new FakeTimeProvider();
        var ignore = new QaGroundLootIgnore();
        var proto = new SimulatedMotorProtocol(time, ignore) { StuckGroundLoot = true };
        proto.SetPosition(-71080, 258580, -3104);
        proto.AddGroundLootAt(114, -71073, 258582, -3104);
        var loot = new LootMotor(proto);

        int pickupsBefore = proto.PickupSendTimes.Count;
        int picked = await loot.LootOwnDropsAsync(CancellationToken.None);
        Assert.Equal(0, picked);
        Assert.True(ignore.IsIgnored(114, time));
        Assert.Equal(pickupsBefore + LootMotor.MaxPickupAttemptsPerItem, proto.PickupSendTimes.Count);

        int pickupsAfterBlacklist = proto.PickupSendTimes.Count;
        int secondPass = await loot.LootOwnDropsAsync(CancellationToken.None);
        Assert.Equal(0, secondPass);
        Assert.Equal(pickupsAfterBlacklist, proto.PickupSendTimes.Count);
    }
}