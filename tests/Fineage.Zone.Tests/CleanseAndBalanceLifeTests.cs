using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Mobius Cleanse (DispelByCategory debuff) and Balance Life (RebalanceHP).</summary>
public sealed class CleanseAndBalanceLifeTests
{
    const int Cleanse = 1409;
    const int BalanceLife = 1335;
    const int HolySpiritOre = 8874;
    const int RaidCurseResist = 4515;
    const int RaidCurseSilence = 4215;
    const int WindWalk = 1204;
    const int Slow = 1160;
    const int DryadRoot = 1201;

    static async Task<(ZoneSession Leader, ZoneEntity LeaderEntity, ZoneSession Member, ZoneEntity MemberEntity)>
        PartyPairAsync(NetTestKit kit, int x = 0, int y = 0, int z = 0)
    {
        var (leader, leaderEntity) = await kit.EnterAsync(classId: 10, level: 80, x: x, y: y, z: z);
        var (member, memberEntity) = await kit.EnterAsync(classId: 10, level: 80, x: x + 20, y: y, z: z);
        Assert.Null(await kit.World.TryPartyInviteAsync(leader, memberEntity.ObjectId, 0, default));
        Assert.Null(await kit.World.TryPartyAnswerAsync(member, leaderEntity.ObjectId, 1, default));
        return (leader, leaderEntity, member, memberEntity);
    }

    static void ApplyDebuff(NetTestKit kit, ZoneEntity target, int skillId, int level = 1)
    {
        var template = kit.Game.Skills.Find(skillId)
            ?? throw new InvalidOperationException($"skill {skillId} missing");
        Assert.True(template.TryLevelData(level, out var data));
        Assert.True(kit.World.ApplyAbnormalFromSkill(template, data, target, force: true));
        kit.World.RefreshRunSpeed(target);
    }

    static void ApplyBuff(NetTestKit kit, ZoneEntity target, int skillId, int level = 1)
    {
        var template = kit.Game.Skills.Find(skillId)
            ?? throw new InvalidOperationException($"skill {skillId} missing");
        Assert.True(template.TryLevelData(level, out var data));
        Assert.True(kit.World.ApplyAbnormalFromSkill(template, data, target, force: true));
    }

    static void ClearBalanceLifeReuse(ZoneEntity player, long nowMs) =>
        player.SkillReuseUntilMs.Remove(BalanceLife);

    static void AssertCastStarted(ZoneEntity player, long nowMs) =>
        Assert.True(player.CastingUntilMs > nowMs, "skill cast should have started");

    [Fact]
    public void Skill_effect_rows_mark_cleanse_and_balance_life()
    {
        var effects = SkillEffectCatalog.LoadDefault();
        Assert.True(effects.TryDispelByCategory(Cleanse, out var dispel));
        Assert.Equal("debuff", dispel.Slot, ignoreCase: true);
        Assert.Equal(100, dispel.Rate);
        Assert.Equal(10, dispel.Max);
        Assert.True(effects.HasRebalanceHp(BalanceLife));
        var skills = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled).Game.Skills;
        foreach (int id in new[] { RaidCurseResist, RaidCurseSilence })
        {
            var raid = skills.Find(id);
            Assert.NotNull(raid);
            Assert.False(raid!.CanBeDispeled);
        }
    }

    [Fact]
    public async Task Cleanse_on_self_removes_dispellable_debuffs_and_keeps_buffs()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Fineage.Zone.Spawns.SpawnCatalog.LoadDefault(), "elven_starting");
        var (session, player) = await kit.EnterAsync(classId: 10, level: 80);
        player.KnownSkills[Cleanse] = 1;
        player.CurMp = 500;
        Assert.Null(await kit.World.TryGiveItemAsync(session, HolySpiritOre, 3, default));

        ApplyBuff(kit, player, WindWalk);
        float runBeforeSlow = player.RunSpeed;
        ApplyDebuff(kit, player, Slow);
        float runDuringSlow = player.RunSpeed;
        Assert.Contains(player.Abnormals, a => a.Id == Slow);
        Assert.Contains(player.Abnormals, a => a.Id == WindWalk);
        Assert.True(runDuringSlow < runBeforeSlow * 0.95f, "Slow should reduce run speed before cleanse");

        long now = kit.Now.ToUnixTimeMilliseconds();
        Assert.Null(await kit.World.TrySkillUseAsync(session, Cleanse, player.ObjectId, CancellationToken.None));
        AssertCastStarted(player, now);
        await kit.World.CompleteCastNowAsync(session);

        Assert.DoesNotContain(player.Abnormals, a => a.Id == Slow);
        Assert.Contains(player.Abnormals, a => a.Id == WindWalk);
        Assert.InRange(player.RunSpeed, runBeforeSlow * 0.99f, runBeforeSlow * 1.01f);
    }

    [Fact]
    public async Task Cleanse_on_friendly_party_member_removes_debuffs_and_cc()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Fineage.Zone.Spawns.SpawnCatalog.LoadDefault(), "elven_starting");
        var (leaderSession, leader, _, member) = await PartyPairAsync(kit);
        leader.KnownSkills[Cleanse] = 1;
        leader.CurMp = 500;
        Assert.Null(await kit.World.TryGiveItemAsync(leaderSession, HolySpiritOre, 2, default));

        ApplyDebuff(kit, member, Slow);
        ApplyDebuff(kit, member, DryadRoot);
        Assert.Contains(member.Abnormals, a => a.Id == DryadRoot);
        leaderSession.SelectedTargetId = member.ObjectId;
        long now = kit.Now.ToUnixTimeMilliseconds();
        Assert.Null(await kit.World.TrySkillUseAsync(leaderSession, Cleanse, member.ObjectId, CancellationToken.None));
        AssertCastStarted(leader, now);
        await kit.World.CompleteCastNowAsync(leaderSession);
        Assert.DoesNotContain(member.Abnormals, a => a.Id == Slow);
        Assert.DoesNotContain(member.Abnormals, a => a.Id == DryadRoot);
    }

    [Fact]
    public async Task Cleanse_refuses_monster_target_without_casting()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Fineage.Zone.Spawns.SpawnCatalog.LoadDefault(), "elven_starting");
        var mob = kit.World.FirstAttackableNpc()!;
        var (session, player) = await kit.EnterAsync(classId: 10, level: 80, x: mob.X, y: mob.Y, z: mob.Z);
        player.KnownSkills[Cleanse] = 1;
        player.CurMp = 500;
        Assert.Null(await kit.World.TryGiveItemAsync(session, HolySpiritOre, 1, default));
        int hpBefore = mob.CurHp;
        session.SelectedTargetId = mob.ObjectId;
        Assert.Null(await kit.World.TrySkillUseAsync(session, Cleanse, mob.ObjectId, CancellationToken.None));
        Assert.Null(player.PendingHit);
        Assert.Equal(hpBefore, mob.CurHp);
    }

    [Theory]
    [InlineData(RaidCurseResist)]
    [InlineData(RaidCurseSilence)]
    public async Task Cleanse_leaves_raid_curse_when_not_dispellable(int raidCurseId)
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Fineage.Zone.Spawns.SpawnCatalog.LoadDefault(), "elven_starting");
        var (leaderSession, leader, _, member) = await PartyPairAsync(kit);
        leader.KnownSkills[Cleanse] = 1;
        leader.CurMp = 500;
        Assert.Null(await kit.World.TryGiveItemAsync(leaderSession, HolySpiritOre, 2, default));
        ApplyDebuff(kit, member, Slow);
        ApplyDebuff(kit, member, raidCurseId);
        leaderSession.SelectedTargetId = member.ObjectId;

        Assert.Null(await kit.World.TrySkillUseAsync(leaderSession, Cleanse, member.ObjectId, CancellationToken.None));
        await kit.World.CompleteCastNowAsync(leaderSession);

        Assert.DoesNotContain(member.Abnormals, a => a.Id == Slow);
        Assert.Contains(member.Abnormals, a => a.Id == raidCurseId);
    }

    [Fact]
    public async Task Balance_life_equalizes_in_range_party_hp_percent()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Fineage.Zone.Spawns.SpawnCatalog.LoadDefault(), "elven_starting");
        var (leaderSession, leader, _, member) = await PartyPairAsync(kit);
        leader.KnownSkills[BalanceLife] = 1;
        leader.CurMp = 500;
        leader.MaxHp = member.MaxHp = 1000;
        leader.CurHp = 200;
        member.CurHp = 1000;

        long now = kit.Now.ToUnixTimeMilliseconds();
        Assert.Null(await kit.World.TrySkillUseAsync(leaderSession, BalanceLife, leader.ObjectId, CancellationToken.None));
        AssertCastStarted(leader, now);
        await kit.World.CompleteCastNowAsync(leaderSession);

        Assert.Equal(600, leader.CurHp);
        Assert.Equal(600, member.CurHp);
    }

    [Fact]
    public async Task Balance_life_uses_proportional_max_hp_pool()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Fineage.Zone.Spawns.SpawnCatalog.LoadDefault(), "elven_starting");
        var (leaderSession, leader, _, member) = await PartyPairAsync(kit);
        leader.KnownSkills[BalanceLife] = 1;
        leader.CurMp = 500;
        leader.MaxHp = 2000;
        member.MaxHp = 1000;
        leader.CurHp = 400;
        member.CurHp = 1000;

        Assert.Null(await kit.World.TrySkillUseAsync(leaderSession, BalanceLife, leader.ObjectId, CancellationToken.None));
        await kit.World.CompleteCastNowAsync(leaderSession);

        Assert.Equal(933, leader.CurHp);
        Assert.Equal(466, member.CurHp);
    }

    [Fact]
    public async Task Balance_life_ignores_dead_out_of_range_and_solo_without_party()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Fineage.Zone.Spawns.SpawnCatalog.LoadDefault(), "elven_starting");
        var (leaderSession, leader, _, member) = await PartyPairAsync(kit);
        leader.KnownSkills[BalanceLife] = 1;
        leader.CurMp = 500;
        leader.MaxHp = 1000;
        leader.CurHp = 200;
        member.MaxHp = 1000;
        member.CurHp = 1000;
        member.X = leader.X + 5000;

        long now = kit.Now.ToUnixTimeMilliseconds();
        Assert.Null(await kit.World.TrySkillUseAsync(leaderSession, BalanceLife, leader.ObjectId, CancellationToken.None));
        AssertCastStarted(leader, now);
        await kit.World.CompleteCastNowAsync(leaderSession);
        Assert.Equal(200, leader.CurHp);
        Assert.Equal(1000, member.CurHp);

        var (soloSession, solo) = await kit.EnterAsync(classId: 10, level: 80);
        solo.KnownSkills[BalanceLife] = 1;
        solo.CurMp = 500;
        solo.MaxHp = 1000;
        solo.CurHp = 200;
        ClearBalanceLifeReuse(solo, now);
        now = kit.Now.ToUnixTimeMilliseconds();
        Assert.Null(await kit.World.TrySkillUseAsync(soloSession, BalanceLife, solo.ObjectId, CancellationToken.None));
        AssertCastStarted(solo, now);
        await kit.World.CompleteCastNowAsync(soloSession);
        Assert.Equal(200, solo.CurHp);

        member.X = leader.X + 20;
        member.CurHp = 1000;
        leader.CurHp = 200;
        member.Dead = true;
        member.CurHp = 0;
        ClearBalanceLifeReuse(leader, now);
        now = kit.Now.ToUnixTimeMilliseconds();
        Assert.Null(await kit.World.TrySkillUseAsync(leaderSession, BalanceLife, leader.ObjectId, CancellationToken.None));
        AssertCastStarted(leader, now);
        await kit.World.CompleteCastNowAsync(leaderSession);
        Assert.Equal(200, leader.CurHp);
    }

    [Fact]
    public void Rebalance_hp_formula_matches_Mobius_percent_pool()
    {
        Assert.Equal(600, ZoneWorld.RebalanceHpFromPool(1000, 1200, 2000));
        Assert.Equal(600, ZoneWorld.RebalanceHpFromPool(1000, 1500, 2500));
        Assert.Equal(400, ZoneWorld.RebalanceHpFromPool(1000, 600, 1500));
    }
}