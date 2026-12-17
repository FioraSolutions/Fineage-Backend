using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Simulation;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Sit / stand / social over real loopback Net sessions driven by the <b>production</b> scheduler
/// (<see cref="NetMoveVisibilityRig.StepTicks"/> → <c>ZoneWorld.StepSimulation</c>, the stage list the live loop runs).
/// Regression for the #1198 sit/stand lock: <c>TickSitTransitions</c> was only called from the test-only
/// <c>RunCombatTickAsync</c>, so on the live server a stand never cleared logical sitting and every move, social and
/// re-sit was refused for the rest of the session.
/// </summary>
[Collection(nameof(NetLoopbackWireCollection))]
[Trait("Category", "Integration")]
public sealed class SocialSitWireTests
{
    const int X = 49000, Y = 50000, Z = -3000;
    static CancellationToken Ct => CancellationToken.None;

    static int TicksFor(int ms) => (ms + ZoneSimulationSettings.StepMilliseconds - 1) / ZoneSimulationSettings.StepMilliseconds + 1;

    static async Task<List<PacketEnvelope>> ActAsync(NetMoveVisibilityRig rig, NetMoveVisibilityRig.Player who, int actionId)
    {
        await who.DrainAsync();
        await who.ActionAsync(actionId);
        rig.StepTicks(1);
        return await who.DrainAsync();
    }

    static List<ChangeWaitTypeNetMsg> Waits(IEnumerable<PacketEnvelope> frames, NetMoveVisibilityRig.Player who) =>
        frames.Where(f => f.Opcode == NetOpcode.ChangeWaitType).Select(f => NetCodec.DecodeChangeWaitType(f.Payload))
            .Where(m => m.EntityValue == who.EntityValue).ToList();

    static List<SocialActionNetMsg> Socials(IEnumerable<PacketEnvelope> frames, NetMoveVisibilityRig.Player who) =>
        frames.Where(f => f.Opcode == NetOpcode.SocialAction).Select(f => NetCodec.DecodeSocialAction(f.Payload))
            .Where(m => m.EntityValue == who.EntityValue).ToList();

    [Fact]
    public async Task Sit_then_stand_clears_logical_sitting_on_the_live_scheduler_and_the_hero_can_move()
    {
        var rig = await NetMoveVisibilityRig.StartAsync(Ct);
        await using var _ = rig;
        var a = await rig.JoinAsync(X, Y, Z);

        var sit = Waits(await ActAsync(rig, a, ActionProtocol.SitStand), a);
        Assert.Equal(ActionProtocol.WaitSitting, Assert.Single(sit).WaitType);
        Assert.True(a.Entity.Sitting);

        rig.StepTicks(TicksFor(ActionProtocol.SitTransitionMillis));
        Assert.False(a.Entity.SittingInProgress);

        var stand = Waits(await ActAsync(rig, a, ActionProtocol.SitStand), a);
        Assert.Equal(ActionProtocol.WaitStanding, Assert.Single(stand).WaitType);

        // StandUpTask (2500 ms) must complete through the scheduler: logical sitting ends, the lock is gone.
        rig.StepTicks(TicksFor(ActionProtocol.SitTransitionMillis));
        Assert.False(a.Entity.Sitting);
        Assert.False(a.Entity.SittingInProgress);

        await a.DrainAsync();
        await a.MoveAsync(X + 300, Y, Z);
        rig.StepTicks(1);
        var frames = await a.DrainAsync();
        Assert.Contains(frames, f => f.Opcode == NetOpcode.MoveState &&
            NetCodec.DecodeMoveState(f.Payload).EntityValue == a.EntityValue);
        Assert.DoesNotContain(frames, f => f.Opcode == NetOpcode.Reject);
    }

    [Fact]
    public async Task Every_panel_social_id_reaches_self_and_peer_as_its_Mobius_wire_id_after_a_sit_and_stand()
    {
        var rig = await NetMoveVisibilityRig.StartAsync(Ct);
        await using var _ = rig;
        var a = await rig.JoinAsync(X, Y, Z);
        var b = await rig.JoinAsync(X + 100, Y, Z);

        // The regression path: the pawn has sat and stood before using emotes.
        await ActAsync(rig, a, ActionProtocol.SitStand);
        rig.StepTicks(TicksFor(ActionProtocol.SitTransitionMillis));
        await ActAsync(rig, a, ActionProtocol.SitStand);
        rig.StepTicks(TicksFor(ActionProtocol.SitTransitionMillis));
        await b.DrainAsync();

        foreach (var (panel, wire) in InterludeSocialTable.All)
        {
            var mine = await ActAsync(rig, a, panel);
            var theirs = await b.DrainAsync();
            var self = Assert.Single(Socials(mine, a));
            Assert.Equal(wire.Value, self.ActionId);
            Assert.Equal(wire.Value, Assert.Single(Socials(theirs, a)).ActionId);
            Assert.DoesNotContain(mine, f => f.Opcode == NetOpcode.Reject);
        }
    }

    [Fact]
    public async Task Social_is_refused_with_a_reject_and_no_broadcast_while_seated_or_locked()
    {
        var rig = await NetMoveVisibilityRig.StartAsync(Ct);
        await using var _ = rig;
        var a = await rig.JoinAsync(X, Y, Z);
        await ActAsync(rig, a, ActionProtocol.SitStand);

        var locked = await ActAsync(rig, a, ActionProtocol.SocialGreeting);
        Assert.Empty(Socials(locked, a));
        Assert.Contains(locked, f => f.Opcode == NetOpcode.Reject);

        rig.StepTicks(TicksFor(ActionProtocol.SitTransitionMillis));
        var seated = await ActAsync(rig, a, ActionProtocol.SocialGreeting);
        Assert.Empty(Socials(seated, a));
        Assert.Contains(seated, f => f.Opcode == NetOpcode.Reject);
    }
}
