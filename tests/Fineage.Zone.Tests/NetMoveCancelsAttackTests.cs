using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Mobius PlayerAI.setIntentionMoveTo: a MoveToLocation drops the ATTACK intention, wherever it points, but while
/// <c>isAttackingNow()</c> it is only saved (<c>_savedIntention = MOVE_TO</c>, ActionFailed) and replayed by
/// <c>notifyActionReadyToAct</c> at the swing end. Mobius onHitTimer has no reach gate, so the swing in flight lands
/// even if the attacker walks off right after it (playtest 2026-11-28: a click next to the mob kept auto-attack
/// alive; a move-click mid-swing cut the swing animation on the client while the hit still landed).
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
                    Level: 1, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [],
                    Lethalable: true)
            ])
        });

    [Fact]
    public async Task Move_next_to_the_target_still_cancels_auto_attack()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Adjacent(), "move-cancel");
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;

        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, CancellationToken.None));
        Assert.Null(await kit.World.TryAttackAsync(session, MobId, CancellationToken.None));
        Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)));
        Assert.Equal(MobId, player.Intent.AutoAttackTargetId);

        long swingEnd = player.Attack.SwingEndUnixMs;
        // A keyboard step / click that stays inside melee reach of the mob is still a move order — but while the
        // swing runs it is only saved: no movement, auto-attack target kept until the swing end.
        int x0 = player.X, y0 = player.Y;
        Assert.Null(await kit.World.TryMoveAsync(session, NetTestKit.ElfX + 10, NetTestKit.ElfY + 10, NetTestKit.ElfZ,
            CancellationToken.None));
        Assert.NotNull(player.Intent.QueuedMove);
        Assert.Equal(MobId, player.Intent.AutoAttackTargetId);
        Assert.Equal((x0, y0), (player.X, player.Y));
        Assert.False(player.MoveActive);

        // At the swing end the saved move replaces the ATTACK intention (and no further swing starts).
        kit.AdvanceToTickCovering(swingEnd);
        kit.World.RunCombatTimersUntilForTest(swingEnd);
        Assert.Null(player.Intent.QueuedMove);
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

    /// <summary>
    /// A move that is only saved behind the swing never reconciles the knownlist. The diff scratch must then read "no
    /// change"; an empty After set made <c>PlanDiff</c> despawn the whole knownlist on the client while the mobs kept
    /// hitting (playtest 2026-11-28: 26 EntityDespawn in one frame).
    /// </summary>
    [Fact]
    public async Task Deferred_move_leaves_the_knownlist_diff_empty()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Adjacent(), "move-cancel");
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0);
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, CancellationToken.None));
        Assert.Null(await kit.World.TryAttackAsync(session, MobId, CancellationToken.None));

        kit.World.BeginKnownlistDiff(session);
        Assert.Null(await kit.World.TryMoveAsync(session, NetTestKit.ElfX + 10, NetTestKit.ElfY + 10, NetTestKit.ElfZ,
            CancellationToken.None));
        kit.World.EndKnownlistDiff();

        Assert.NotNull(player.Intent.QueuedMove);
        Assert.Contains(MobId, kit.World.KnownlistDiffBefore);
        Assert.True(kit.World.KnownlistDiffBefore.SetEquals(kit.World.KnownlistDiffAfter));
    }

    [Fact]
    public async Task Newer_attack_click_replaces_a_move_saved_during_the_swing()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Adjacent(), "move-cancel");
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0);
        var (bridge, _) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;

        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, CancellationToken.None));
        Assert.Null(await kit.World.TryAttackAsync(session, MobId, CancellationToken.None));
        Assert.Null(await kit.World.TryMoveAsync(session, NetTestKit.ElfX + 10, NetTestKit.ElfY + 10, NetTestKit.ElfZ,
            CancellationToken.None));
        Assert.NotNull(player.Intent.QueuedMove);
        Assert.Null(await kit.World.TryAttackAsync(session, MobId, CancellationToken.None));
        Assert.Null(player.Intent.QueuedMove);
        Assert.Equal(MobId, player.Intent.AutoAttackTargetId);
    }

    [Fact]
    public async Task Started_swing_lands_after_the_attacker_walks_out_of_reach()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Adjacent(), "move-cancel");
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

        // Run away right after the swing started: the move is saved, the swing lands, then the player runs off.
        Assert.Null(await kit.World.TryMoveAsync(session, NetTestKit.ElfX - 600, NetTestKit.ElfY, NetTestKit.ElfZ,
            CancellationToken.None));
        for (long t = swingAt + ZoneCombat.AutoAttackTickMs; t <= swingAt + 3 * ZoneCombat.AutoAttackIntervalMs; t += ZoneCombat.AutoAttackTickMs)
        {
            kit.AdvanceToTickCovering(t);
            await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        }

        Assert.False(ZoneCombat.Within(player.X, player.Y, mob.X, mob.Y, 100));
        Assert.Equal(hpBefore - swing.Damage, mob.CurHp);
    }

    [Fact]
    public async Task Move_then_attack_spam_cannot_beat_the_swing_time()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Adjacent(), "move-cancel");
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;

        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, CancellationToken.None));
        Assert.Null(await kit.World.TryAttackAsync(session, MobId, CancellationToken.None));
        long firstSwing = kit.Now.ToUnixTimeMilliseconds();
        long attackEnd = player.Attack.SwingEndUnixMs;
        Assert.True(attackEnd > firstSwing);

        // Playtest 15:15: a ground click next to the mob, then the mob again, every tick (200 ms).
        var swingTimes = new List<long> { firstSwing };
        int seen = 1;
        long end = firstSwing + 4 * (attackEnd - firstSwing);
        for (long t = firstSwing + ZoneCombat.AutoAttackTickMs; t <= end; t += ZoneCombat.AutoAttackTickMs)
        {
            kit.AdvanceToTickCovering(t);
            Assert.Null(await kit.World.TryMoveAsync(session, NetTestKit.ElfX + 5, NetTestKit.ElfY + 5, NetTestKit.ElfZ,
                CancellationToken.None));
            Assert.Null(await kit.World.TryAttackAsync(session, MobId, CancellationToken.None));
            await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
            int count = rec.Of(nameof(IWorldEventPublisher.FanoutAttackState))
                .Count(args => Assert.IsType<AttackMsg>(args[1]).AttackerObjectId == player.ObjectId);
            // Swings start at their exact millisecond (ready-to-act timer), not on the tick that saw them.
            Assert.True(count - seen <= 1, $"{count - seen} swings in one 200 ms tick");
            for (; seen < count; seen++)
                swingTimes.Add(player.Attack.SwingStartUnixMs);
        }

        long swingMs = attackEnd - firstSwing;
        Assert.True(swingTimes.Count >= 3, $"spam should still swing at the attack speed, got {swingTimes.Count}");
        for (int i = 1; i < swingTimes.Count; i++)
            Assert.True(swingTimes[i] - swingTimes[i - 1] >= swingMs,
                $"swing {i} started {swingTimes[i] - swingTimes[i - 1]} ms after the previous one; attack time is {swingMs} ms");
    }
}
