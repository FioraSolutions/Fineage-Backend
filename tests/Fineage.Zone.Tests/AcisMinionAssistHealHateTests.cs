using Fineage.Game.Skills;
using Fineage.Zone.Simulation;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis <c>MinionList.onAssist</c> and <c>L2AttackableAIScript.onSkillSee</c> (FIN-1058 PR B).</summary>
public sealed class AcisMinionAssistHealHateTests
{
    const int GremlinNpcId = 20001;
    const int MasterId = 9_058_001;
    const int MinionAId = 9_058_002;
    const int MinionBId = 9_058_003;
    const int MobId = 9_058_010;

    static SpawnCatalog AssistMap(bool raidMaster = false, int minionBX = 40) =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["acis_assist"] = new("acis_assist", true,
            [
                new SpawnNpcDefinition(MasterId, GremlinNpcId, "Master",
                    NetTestKit.ElfX, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 50_000, 1f, 1f, 60, 0, "",
                    raidMaster ? "RaidBoss" : "Monster",
                    Level: 30, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, Lethalable: true),
                new SpawnNpcDefinition(MinionAId, GremlinNpcId, "MinionA",
                    NetTestKit.ElfX + 30, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 50_000, 1f, 1f, 60, 0, "",
                    "Monster", Level: 30, Lethalable: true),
                new SpawnNpcDefinition(MinionBId, GremlinNpcId, "MinionB",
                    NetTestKit.ElfX + minionBX, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 50_000, 1f, 1f, 60, 0, "",
                    "Monster", Level: 30, Lethalable: true),
                new SpawnNpcDefinition(MobId, GremlinNpcId, "Fighter",
                    NetTestKit.ElfX + 80, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 50_000, 1f, 1f, 60, 0, "",
                    "Monster", Level: 20, Lethalable: true),
            ])
        });

    static async Task<(NetTestKit Kit, ZoneEntity Player, ZoneEntity Master, ZoneEntity MinionA, ZoneEntity MinionB, ZoneEntity Mob)>
        EnterAssistAsync(bool raidMaster = false, int minionBX = 40)
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, AssistMap(raidMaster, minionBX), "acis_assist",
            regionExecutor: SequentialRegionExecutor.Instance);
        var (_, player) = await kit.EnterAsync(classId: 25, x: NetTestKit.ElfX + 100);
        Assert.True(kit.World.TryGetEntityById(MasterId, out var master));
        Assert.True(kit.World.TryGetEntityById(MinionAId, out var minionA));
        Assert.True(kit.World.TryGetEntityById(MinionBId, out var minionB));
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        master.MinionIds.Clear();
        master.MinionIds.Add(MinionAId);
        master.MinionIds.Add(MinionBId);
        master.PrivatesSpawned = true;
        minionA.LeaderObjectId = master.ObjectId;
        minionB.LeaderObjectId = master.ObjectId;
        return (kit, player, master, minionA, minionB, mob);
    }

    static void PrimeMobFighting(ZoneEntity mob, ZoneEntity tank, int otherTargetId = 0)
    {
        mob.HateList.Clear();
        mob.HateList[tank.ObjectId] = 500;
        if (otherTargetId > 0)
            mob.HateList[otherTargetId] = 400;
        mob.AggroTargetId = tank.ObjectId;
    }

    [Fact]
    public async Task Master_hit_adds_10_hate_on_idle_minions_per_acis_382()
    {
        var (kit, player, master, minionA, minionB, _) = await EnterAssistAsync();
        kit.World.ApplyNpcDamageOnStep(player, master, 50);
        Assert.Equal(10L, minionA.HateList.GetValueOrDefault(player.ObjectId));
        Assert.Equal(10L, minionB.HateList.GetValueOrDefault(player.ObjectId));
    }

    [Fact]
    public async Task Minion_hit_adds_1_hate_on_sibling_minions_and_wakes_idle_master()
    {
        var (kit, player, master, minionA, minionB, _) = await EnterAssistAsync();
        master.AggroTargetId = 0;
        kit.World.ApplyNpcDamageOnStep(player, minionA, 50);
        Assert.Equal(1L, master.HateList.GetValueOrDefault(player.ObjectId));
        Assert.Equal(1L, minionB.HateList.GetValueOrDefault(player.ObjectId));
        // Victim gets onAssist aggro (1) plus retail damage hate on the hit itself (aCis addDamageHate on reduceCurrentHp).
        long victimHate = ZoneWorld.DamageHate(50, minionA.Level) + 1L;
        Assert.Equal(victimHate, minionA.HateList.GetValueOrDefault(player.ObjectId));
    }

    [Fact]
    public async Task Minion_already_in_combat_does_not_switch_when_sibling_is_hit()
    {
        var (kit, player, _, minionA, minionB, _) = await EnterAssistAsync();
        var (_, decoy) = await kit.EnterAsync(x: NetTestKit.ElfX + 200);
        minionB.AggroTargetId = decoy.ObjectId;
        minionB.HateList[decoy.ObjectId] = 50;
        kit.World.ApplyNpcDamageOnStep(player, minionA, 50);
        Assert.False(minionB.HateList.ContainsKey(player.ObjectId));
        Assert.Equal(decoy.ObjectId, minionB.AggroTargetId);
    }

    [Fact]
    public async Task Dead_master_does_not_assist_minions()
    {
        var (kit, player, master, _, minionB, _) = await EnterAssistAsync();
        master.Dead = true;
        master.CurHp = 0;
        kit.World.ApplyNpcDamageOnStep(player, minionB, 50);
        Assert.Empty(master.HateList);
    }

    [Fact]
    public async Task Raid_master_hit_uses_100_hate_on_minions()
    {
        var (kit, player, master, minionA, _, _) = await EnterAssistAsync(raidMaster: true);
        kit.World.ApplyNpcDamageOnStep(player, master, 50);
        Assert.Equal(100L, minionA.HateList.GetValueOrDefault(player.ObjectId));
    }

    [Fact]
    public async Task Minion_far_from_master_still_assists_per_acis_382_minion_list()
    {
        const int farOffset = 2500;
        var (kit, player, master, minionA, minionB, _) = await EnterAssistAsync(minionBX: farOffset);
        Assert.Equal(NetTestKit.ElfX + farOffset, minionB.X);
        // Follow-AI can mark an out-of-offset minion in combat before the assist hit; aCis still assists idle privates.
        minionB.AggroTargetId = 0;
        minionB.HateList.Clear();
        kit.World.ApplyNpcDamageOnStep(player, minionA, 50);
        Assert.True(master.HateList.ContainsKey(player.ObjectId));
        Assert.Equal(1L, minionB.HateList.GetValueOrDefault(player.ObjectId));
    }

    static SpawnCatalog HealMap() =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["acis_heal_hate"] = new("acis_heal_hate", true,
            [
                new SpawnNpcDefinition(MobId, GremlinNpcId, "Mob",
                    NetTestKit.ElfX + 50, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 50_000, 1f, 1f, 60, 0, "",
                    "Monster", Level: 20, Lethalable: true),
            ])
        });

    [Fact]
    public async Task Heal_on_fighters_target_adds_acis_skill_see_hate_on_caster()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, HealMap(), "acis_heal_hate");
        var (_, tank) = await kit.EnterAsync(classId: 10, x: NetTestKit.ElfX + 50);
        var (_, healer) = await kit.EnterAsync(classId: 16, x: NetTestKit.ElfX + 60);
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        mob.X = tank.X + 5;
        mob.Y = tank.Y;
        PrimeMobFighting(mob, tank);

        var heal = kit.Game.Skills.Require(1011);
        var levelData = heal.LevelData(1);
        int aggroPoints = heal.EffectPointAt(1);
        long expected = ZoneWorld.AcisSkillSeeAggroHate(aggroPoints, mob.Level);

        Assert.True(kit.World.ApplyRecoveryEffects(healer, tank, heal, levelData, 1));
        Assert.Equal(expected, mob.HateList.GetValueOrDefault(healer.ObjectId));
    }

    [Fact]
    public async Task Heal_hate_applies_when_healer_not_in_party_with_target()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, HealMap(), "acis_heal_hate");
        var (_, tank) = await kit.EnterAsync();
        var (_, healer) = await kit.EnterAsync(x: NetTestKit.ElfX + 20);
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        PrimeMobFighting(mob, tank);

        var heal = kit.Game.Skills.Require(1011);
        var levelData = heal.LevelData(1);
        long expected = ZoneWorld.AcisSkillSeeAggroHate(heal.EffectPointAt(1), mob.Level);

        Assert.True(kit.World.ApplyRecoveryEffects(healer, tank, heal, levelData, 1));
        Assert.Equal(expected, mob.HateList.GetValueOrDefault(healer.ObjectId));
    }

    [Fact]
    public async Task Mob_beyond_1000_units_does_not_gain_heal_hate()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, HealMap(), "acis_heal_hate");
        var (_, tank) = await kit.EnterAsync();
        var (_, healer) = await kit.EnterAsync(x: NetTestKit.ElfX + 20);
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        mob.X = tank.X + 1100;
        mob.Y = tank.Y;
        PrimeMobFighting(mob, tank);

        var heal = kit.Game.Skills.Require(1011);
        Assert.True(kit.World.ApplyRecoveryEffects(healer, tank, heal, heal.LevelData(1), 1));
        Assert.False(mob.HateList.ContainsKey(healer.ObjectId));
    }

    [Fact]
    public async Task Buff_with_aggro_points_adds_same_skill_see_hate_formula()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, HealMap(), "acis_heal_hate");
        var (_, tank) = await kit.EnterAsync();
        var (_, buffer) = await kit.EnterAsync(classId: 16, x: NetTestKit.ElfX + 20);
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        PrimeMobFighting(mob, tank);

        var windWalk = kit.Game.Skills.Require(1204);
        int level = 1;
        long expected = ZoneWorld.AcisSkillSeeAggroHate(windWalk.EffectPointAt(level), mob.Level);

        kit.World.ApplyAcisAttackableSkillSeeAggro(buffer, [tank], windWalk, level);
        Assert.Equal(expected, mob.HateList.GetValueOrDefault(buffer.ObjectId));
    }
}