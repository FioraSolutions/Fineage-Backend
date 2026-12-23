using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Mobius <c>restoreEffects</c>: persisted crowd-control abnormals must restore the same move/skill gates as a live application (#1394).
/// </summary>
public sealed class ZoneCrowdControlPersistTests
{
    static ZoneEntity RaidBoss(int level) => new()
    {
        ObjectId = 1,
        Kind = ZoneEntityKind.Npc,
        NpcType = "RaidBoss",
        Attackable = true,
        Level = level,
        MaxHp = 10_000,
        CurHp = 10_000
    };

    [Fact]
    public async Task Raid_curse_turn_stone_blocks_move_and_skills_after_relog()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        BenchPlayer me = await kit.EnterAsync(account: "petrifrelog", name: "Petrified", level: 39);
        me.Player.KnownSkills[3] = 1;
        var raid = RaidBoss(30);
        Assert.True(kit.World.TryApplyRaidCurse(raid, me.Player, magicSkill: false));
        Assert.Equal("TURN_STONE", Assert.Single(me.Player.Abnormals, a => a.Id == 4515).Slot);
        await AssertImmobilizedAndBlockedAsync(kit, me);

        await kit.World.LeaveAsync(me.Session, CancellationToken.None);
        BenchPlayer again = await kit.EnterAsync(account: "petrifrelog", name: "Petrified", level: 39, clearRecorder: false);
        again.Player.KnownSkills[3] = 1;
        Assert.Equal("TURN_STONE", Assert.Single(again.Player.Abnormals, a => a.Id == 4515).Slot);
        Assert.True(kit.World.TryBuildNetAbnormalStatus(again.Session, out var wire));
        var effect = Assert.Single(wire.Effects, e => e.Id == 4515);
        Assert.Equal("TURN_STONE", effect.Slot);
        Assert.Equal("FLESH_STONE", effect.Visual);
        await AssertImmobilizedAndBlockedAsync(kit, again);
    }

    [Fact]
    public async Task Persisted_stun_blocks_move_after_relog()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        long now = kit.Now().ToUnixTimeMilliseconds();
        const int stunSkillId = 48;
        BenchPlayer stunned = await kit.EnterAsync(account: "stunrelog", name: "Stunned", level: 10);
        Assert.True(ZoneAbnormals.Apply(stunned.Player.Abnormals, stunSkillId, 1, durationSeconds: 60, nowUnixMs: now,
            skillLevel: 1, slot: "STUN"));
        await kit.World.LeaveAsync(stunned.Session, CancellationToken.None);
        BenchPlayer stunnedAgain = await kit.EnterAsync(account: "stunrelog", name: "Stunned", clearRecorder: false);
        Assert.Equal(ActionProtocol.Immobilized,
            await kit.World.TryMoveAsync(stunnedAgain.Session, stunnedAgain.Player.X + 100, stunnedAgain.Player.Y,
                stunnedAgain.Player.Z, default));
        Assert.True(ZoneWorld.IsActionBlocked(stunnedAgain.Player));
    }

    [Fact]
    public async Task Persisted_root_blocks_move_but_not_skills_after_relog()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        long now = kit.Now().ToUnixTimeMilliseconds();
        const int rootSkillId = 107;
        BenchPlayer rooted = await kit.EnterAsync(account: "rootrelog", name: "Rooted", level: 10);
        Assert.True(ZoneAbnormals.Apply(rooted.Player.Abnormals, rootSkillId, 1, durationSeconds: 60, nowUnixMs: now,
            skillLevel: 1, slot: "ROOT_MAGICALLY"));
        await kit.World.LeaveAsync(rooted.Session, CancellationToken.None);
        BenchPlayer rootedAgain = await kit.EnterAsync(account: "rootrelog", name: "Rooted", clearRecorder: false);
        Assert.True(ZoneWorld.IsImmobilized(rootedAgain.Player));
        Assert.False(ZoneWorld.IsActionBlocked(rootedAgain.Player));
        Assert.Equal(ActionProtocol.Immobilized,
            await kit.World.TryMoveAsync(rootedAgain.Session, rootedAgain.Player.X + 100, rootedAgain.Player.Y,
                rootedAgain.Player.Z, default));
    }

    [Fact]
    public async Task After_restored_abnormal_expires_move_works_again()
    {
        long nowMs = 2_000_000_000_000;
        var kit = new WorldBench(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            clock: () => DateTimeOffset.FromUnixTimeMilliseconds(Volatile.Read(ref nowMs)));
        BenchPlayer me = await kit.EnterAsync(account: "ccexpire", name: "Short", level: 39);
        long now = kit.Now().ToUnixTimeMilliseconds();
        Assert.True(ZoneAbnormals.Apply(me.Player.Abnormals, 4515, 99, durationSeconds: 2, nowUnixMs: now,
            skillLevel: 1, slot: "TURN_STONE"));
        await kit.World.LeaveAsync(me.Session, CancellationToken.None);
        BenchPlayer again = await kit.EnterAsync(account: "ccexpire", name: "Short", clearRecorder: false);
        Assert.True(ZoneWorld.IsImmobilized(again.Player));

        Interlocked.Add(ref nowMs, 5_000);
        await kit.World.RunAbnormalTickAsync(CancellationToken.None);
        Assert.Empty(again.Player.Abnormals);
        Assert.False(ZoneWorld.IsImmobilized(again.Player));
        Assert.Null(await kit.World.TryMoveAsync(again.Session, again.Player.X + 200, again.Player.Y, again.Player.Z,
            default));
    }

    [Fact]
    public async Task Validate_position_reports_drift_while_immobilized_after_relog()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var who = kit.Create(classId: 0, race: 0);
        var (session, player) = await kit.EnterAsync(who);
        long now = kit.Now.ToUnixTimeMilliseconds();
        Assert.True(ZoneAbnormals.Apply(player.Abnormals, 4515, 99, durationSeconds: 120, nowUnixMs: now,
            skillLevel: 1, slot: "TURN_STONE"));

        await kit.World.LeaveAsync(session, CancellationToken.None);
        var (session2, player2) = await kit.EnterAsync(who);
        Assert.True(ZoneWorld.IsImmobilized(player2));

        Assert.True(kit.World.ValidateClientPosition(session2, player2.X + 80, player2.Y, player2.Z, out int dxy, out _),
            $"keyboard drift while petrified should be corrected; dxy={dxy}");
    }

    static async Task AssertImmobilizedAndBlockedAsync(WorldBench kit, BenchPlayer who)
    {
        Assert.True(ZoneWorld.IsImmobilized(who.Player));
        Assert.True(ZoneWorld.IsActionBlocked(who.Player));
        Assert.Equal(ActionProtocol.Immobilized,
            await kit.World.TryMoveAsync(who.Session, who.Player.X + 200, who.Player.Y, who.Player.Z, default));
        Assert.Equal(SkillProtocol.Muted,
            await kit.World.TrySkillUseAsync(who.Session, 3, who.Player.ObjectId, default));
    }
}