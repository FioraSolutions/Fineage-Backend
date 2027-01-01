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
        var task = rest.RunRestSessionAsync(new RestThresholds(0.40, 0.85), CancellationToken.None);
        for (int i = 0; i < 50 && !proto.IsSitting && !task.IsCompleted; i++)
            await Task.Delay(1);
        Assert.True(proto.IsSitting);

        var outcome = await task;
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
    public void Exit_waypoints_skip_legs_already_passed()
    {
        var forward = StarterTempleExits.ResolveApproachWaypoints(
            -71384, 258304, -3104,
            destX: -71292, destY: 258524, destZ: -3148);
        Assert.Single(forward);
        Assert.Equal(-71292, forward[0].X);
        Assert.Equal(258524, forward[0].Y);
    }

    [Fact]
    public void Gremlin_yard_position_is_not_hall_interior()
    {
        Assert.False(StarterTempleExits.IsInsideTalkingIslandHallInterior(-71372, 258589, -3104));
        Assert.True(StarterTempleExits.IsInsideTalkingIslandHallInterior(-71338, 258271, -3104));
    }
}