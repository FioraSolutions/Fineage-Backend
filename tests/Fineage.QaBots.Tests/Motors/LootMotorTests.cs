using Fineage.QaBots.Motors;
using Fineage.QaBots.Tests.Supervisor;
using Xunit;

namespace Fineage.QaBots.Tests.Motors;

public sealed class LootMotorTests
{
    [Fact]
    public async Task Pickup_reject_caps_attempts_and_enforces_pacing()
    {
        var time = new FakeTimeProvider();
        var proto = new SimulatedMotorProtocol(time) { RejectAllPickups = true };
        proto.AddGroundLoot(7001);
        var loot = new LootMotor(proto);

        int picked = await loot.LootOwnDropsAsync(CancellationToken.None);

        Assert.Equal(0, picked);
        Assert.InRange(proto.PickupSendTimes.Count, 1, LootMotor.MaxPickupAttemptsPerItem);
        for (int i = 1; i < proto.PickupSendTimes.Count; i++)
        {
            TimeSpan gap = proto.PickupSendTimes[i] - proto.PickupSendTimes[i - 1];
            Assert.True(gap >= LootMotor.MinPickupSpacing - TimeSpan.FromMilliseconds(1));
        }
    }

    [Fact]
    public async Task Distant_drop_triggers_one_approach_before_pickup()
    {
        var time = new FakeTimeProvider();
        var proto = new SimulatedMotorProtocol(time);
        proto.AddGroundLootAt(7101, -71200, 258600, -3104);
        var move = new MoveToMotor(proto);
        var loot = new LootMotor(proto, move);

        int picked = await loot.LootOwnDropsAsync(CancellationToken.None);

        Assert.Equal(1, picked);
        Assert.NotEmpty(proto.Moves);
    }
}