using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Mobius PlayerAI.setIntentionMoveTo: a MoveToLocation drops the ATTACK intention, wherever it points. And Mobius
/// onHitTimer has no reach gate, so a swing already started lands even if the attacker walked off meanwhile
/// (playtest 2026-11-28: a click next to the mob kept auto-attack alive; a hit shown by the client was dropped).
/// </summary>
[Trait("Category", "Integration")]
public sealed class NetMoveCancelsAttackTests
{
    const int MobId = 9_300_002;

    static SpawnCatalog Adjacent() =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["move-cancel"] = new("move-cancel", true,
            [
                new SpawnNpcDefinition(MobId, 90_001, "Gremlin", NetTestKit.ElfX + 30, NetTestKit.ElfY, NetTestKit.ElfZ,
                    0, true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 1, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [])
            ])
        });

    [Fact]
    public async Task Move_next_to_the_target_still_cancels_auto_attack()
    {
        var kit = new NetTestKit(Adjacent(), "move-cancel");
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;

        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, CancellationToken.None));
        Assert.Null(await kit.World.TryAttackAsync(session, MobId, CancellationToken.None));
        Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)));
        Assert.Equal(MobId, player.Intent.AutoAttackTargetId);

        // A keyboard step / click that stays inside melee reach of the mob is still a move order.
        Assert.Null(await kit.World.TryMoveAsync(session, NetTestKit.ElfX + 10, NetTestKit.ElfY + 10, NetTestKit.ElfZ,
            CancellationToken.None));
        Assert.Equal(0, player.Intent.AutoAttackTargetId);
        Assert.Equal(0, player.Intent.ApproachTargetId);

        // No further swing on the next auto-attack slots.
        long start = kit.Now.ToUnixTimeMilliseconds();
        for (int i = 1; i <= 3; i++)
        {
            kit.AdvanceToTickCovering(start + i * ZoneCombat.AutoAttackIntervalMs);
            await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        }
        // Only the player's swings count: the mob may hit back.
        Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutAttackState))
            .Select(args => Assert.IsType<AttackMsg>(args[1])),
            a => a.AttackerObjectId == player.ObjectId);
    }

    [Fact]
    public async Task Started_swing_lands_after_the_attacker_walks_out_of_reach()
    {
        var kit = new NetTestKit(Adjacent(), "move-cancel");
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0);
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;

        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, CancellationToken.None));
        Assert.Null(await kit.World.TryAttackAsync(session, MobId, CancellationToken.None));
        var swing = Assert.IsType<AttackMsg>(Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)))[1]);
        Assert.Equal(player.ObjectId, swing.AttackerObjectId);
        int hpBefore = mob.CurHp;
        long swingAt = kit.Now.ToUnixTimeMilliseconds();

        // Run away right after the swing started; the timed move carries the player out of reach before hitTime.
        Assert.Null(await kit.World.TryMoveAsync(session, NetTestKit.ElfX - 600, NetTestKit.ElfY, NetTestKit.ElfZ,
            CancellationToken.None));
        for (long t = swingAt + ZoneCombat.AutoAttackTickMs; t <= swingAt + ZoneCombat.AutoAttackIntervalMs; t += ZoneCombat.AutoAttackTickMs)
        {
            kit.AdvanceToTickCovering(t);
            await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        }

        Assert.False(ZoneCombat.Within(player.X, player.Y, mob.X, mob.Y, 100));
        Assert.Equal(hpBefore - swing.Damage, mob.CurHp);
    }
}
