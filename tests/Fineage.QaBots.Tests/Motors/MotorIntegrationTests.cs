using Fineage.QaBots.Motors;
using Fineage.QaBots.Tests.Supervisor;
using Xunit;

namespace Fineage.QaBots.Tests.Motors;

public sealed class MotorIntegrationTests
{
    [Fact]
    public async Task Rest_remains_seated_until_stand_threshold()
    {
        var time = new FakeTimeProvider();
        var proto = new SimulatedMotorProtocol(time);
        proto.SetHp(120, 400);
        proto.SetHpRegenPerTick(20);
        var rest = new RestMotor(proto);

        Assert.False(proto.IsSitting);
        var outcome = await rest.RunRestSessionAsync(new RestThresholds(0.40, 0.85), CancellationToken.None);
        Assert.Equal(RestMotorOutcome.Recovered, outcome);
        Assert.False(proto.IsSitting);
        Assert.True(RestMotor.HpFraction(proto.Observe()) >= 0.85);
    }

    [Fact]
    public async Task Attack_interrupts_rest()
    {
        var time = new FakeTimeProvider();
        var proto = new SimulatedMotorProtocol(time);
        proto.SetHp(100, 400);
        proto.SetHpRegenPerTick(1);
        var rest = new RestMotor(proto);
        proto.EnqueueIncomingAttack(3003);

        var outcome = await rest.RunRestSessionAsync(RestMotor.MotorDefaults, CancellationToken.None);
        Assert.Equal(RestMotorOutcome.InterruptedByAttack, outcome);
    }

    [Fact]
    public async Task Loot_picks_up_all_ground_items_in_range()
    {
        var time = new FakeTimeProvider();
        var proto = new SimulatedMotorProtocol(time);
        proto.AddGroundLoot(9001, 9002, 9003);
        var loot = new LootMotor(proto);

        int picked = await loot.LootOwnDropsAsync(CancellationToken.None);
        Assert.Equal(3, picked);
        Assert.Empty(proto.ListGroundLootInRange(LootMotor.LootRange));
    }

    [Fact]
    public async Task Autonomous_hunt_path_loots_all_drops_after_kill()
    {
        var time = new FakeTimeProvider();
        var proto = new SimulatedMotorProtocol(time);
        var move = new MoveToMotor(proto);
        var fight = new FightMotor(proto, move);
        proto.AddGroundLoot(8001, 8002);
        proto.AutoKillOnAttack = true;

        var result = await fight.HuntOnceAsync(null, CancellationToken.None);
        Assert.Equal(MoveResultKind.Arrived, result.Kind);
        Assert.Empty(proto.ListGroundLootInRange(LootMotor.LootRange));
    }

    [Fact]
    public void Gremlin_yard_position_is_not_hall_interior()
    {
        static bool hall(int x, int y, int z) =>
            z is >= -3116 and <= -3090
            && x is >= -71450 and <= -71300
            && y is >= 258220 and <= 258400;
        Assert.False(hall(-71372, 258589, -3104));
        Assert.True(hall(-71338, 258271, -3104));
    }
}