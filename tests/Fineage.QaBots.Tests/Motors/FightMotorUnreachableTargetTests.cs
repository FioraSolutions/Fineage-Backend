using Fineage.QaBots.Motors;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Sdk;
using Fineage.QaBots.Tests.Supervisor;
using Xunit;

namespace Fineage.QaBots.Tests.Motors;

public sealed class FightMotorUnreachableTargetTests
{
    [Fact]
    public async Task Invulnerable_target_is_session_ignored_without_spamming_hunt_anchor_moves()
    {
        var time = new FakeTimeProvider();
        var proto = new SimulatedMotorProtocol(time) { InvulnerableTarget = true };
        proto.SetTargetAlive(2002, alive: false);
        proto.SetPosition(-71_288, 258_440, -3104);
        proto.AddAttackTarget(93_110, -71_288, 258_398, -3104);
        var move = new MoveToMotor(proto);
        var fight = new FightMotor(proto, move);
        var hunt = new QaHuntSliceContext(
            HuntingGroundSelector.Require("ti_gremlins"),
            6,
            null,
            (0, 0, 0));

        await fight.HuntOnceAsync(hunt, CancellationToken.None);

        Assert.True(proto.IsHuntTargetIgnored(93_110));
        Assert.True(proto.Moves.Count <= 1, $"unexpected move spam: {string.Join(", ", proto.Moves.Select(m => $"{m.DestX},{m.DestY}"))}");
    }

    [Fact]
    public async Task Hunt_anchor_move_skipped_while_combat_approach_pending()
    {
        var time = new FakeTimeProvider();
        var proto = new SimulatedMotorProtocol(time) { SimulatePendingCombatApproach = true };
        proto.SetTargetAlive(2002, alive: false);
        var move = new MoveToMotor(proto);
        var fight = new FightMotor(proto, move);
        var hunt = new QaHuntSliceContext(
            HuntingGroundSelector.Require("ti_gremlins"),
            6,
            null,
            (-71_338, 258_271, -3104));

        MoveResult result = await fight.HuntOnceAsync(hunt, CancellationToken.None);

        Assert.Equal(MoveResultKind.Blocked, result.Kind);
        Assert.Contains("combat approach", result.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(proto.Moves);
    }
}