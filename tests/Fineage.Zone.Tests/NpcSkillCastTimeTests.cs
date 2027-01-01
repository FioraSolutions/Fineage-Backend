using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Geo;
using Fineage.Zone.Net;
using Fineage.Zone.Npcs;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// NPC cast timing through <see cref="ZoneWorld.NpcCastTimes"/> / attack and support cast entry points:
/// aCis <c>beginCast</c> (per-rank hit/cool, Cspd/Pspd scaling, spiritshot, static/signet rows, 500 ms hit floor).
/// </summary>
public sealed class NpcSkillCastTimeTests
{
    const int AntPatrol = 20084;
    const int GreyclawKutus = 25001;
    const int Windstrike = 4001;
    const int BossMight = 4173;
    const int SoulBreaker = 281;
    const int MobObjectId = 9_000_300;

    sealed class AlwaysRoll : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
        public override double NextDouble() => 0d;
    }

    static (NetTestKit Kit, NetBridgeRecorder Recorder, ZoneEntity Mob) SpawnMob(
        NpcTemplate template, int objectId = MobObjectId)
    {
        var row = SpawnCatalog.FromTemplate(objectId, template, 20_000, 20_000, -3400, heading: 0);
        var kit = new NetTestKit(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                ["npccast"] = new("npccast", true, [row])
            }),
            "npccast",
            geo: GeoEngine.Empty,
            combatRandom: new AlwaysRoll());
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        Assert.True(kit.World.TryGetEntityById(objectId, out var mob));
        return (kit, rec, mob);
    }

    static async Task<MagicSkillUseMsg> RunAttackSkillCastAsync(
        NetTestKit kit, NetBridgeRecorder rec, ZoneEntity mob, int skillId, int level)
    {
        var (session, victim) = await kit.EnterAsync();
        var template = TestCatalogs.Game.Skills.Require(skillId);
        int castRange = template.AcisCastRange > 0 ? template.AcisCastRange : template.CastRange;
        // aCis thinkAttack short/long buckets: short only when dist &lt;= 150, long only when dist &gt; 150.
        int separation = castRange > 150 ? 200 : 40;
        victim.X = mob.X - separation;
        victim.Y = mob.Y;
        victim.Z = mob.Z;
        victim.MaxHp = victim.CurHp = 50_000;
        session.X = victim.X;
        session.Y = victim.Y;
        session.Z = victim.Z;
        kit.World.MoveAoiNow(victim.ObjectId, victim.X, victim.Y);
        mob.CurMp = mob.MaxMp = 10_000;
        mob.Heading = 32_768;
        kit.World.SetAggroTarget(mob, victim.ObjectId);
        mob.NextMobAttackMs = 0;

        rec.Calls.Clear();
        kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + 100);
        await kit.World.RunCombatTickAsync(CancellationToken.None);

        return rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse))
            .Select(c => Assert.IsType<MagicSkillUseMsg>(c[1]))
            .Single(m => m.SkillId == skillId && m.CasterObjectId == mob.ObjectId);
    }

    [Fact]
    public async Task Npc_windstrike_rank10_ant_patrol_exact_hit_and_cast_ms()
    {
        var template = NpcCatalog.LoadDefault().Get(AntPatrol) with
        {
            AiSkills = [new NpcAiSkill(Windstrike, 10)],
            MinSkillChance = 100,
            MaxSkillChance = 100
        };
        var (kit, rec, mob) = SpawnMob(template);

        var use = await RunAttackSkillCastAsync(kit, rec, mob, Windstrike, 10);
        Assert.Equal(10, use.SkillLevel);
        Assert.Equal(1000, use.HitTimeMs);
        Assert.Equal(1000, use.CastTimeMs);
    }

    [Fact]
    public async Task Npc_windstrike_rank10_wit70_raid_boss_scales_cast_by_capped_cspd()
    {
        var kutus = NpcCatalog.LoadDefault().Get(GreyclawKutus);
        var template = NpcCatalog.LoadDefault().Get(AntPatrol) with
        {
            CastSpeed = kutus.CastSpeed,
            AiSkills = [new NpcAiSkill(Windstrike, 10)],
            MinSkillChance = 100,
            MaxSkillChance = 100
        };
        Assert.Equal(3819, template.CastSpeed);
        var (kit, rec, mob) = SpawnMob(template, objectId: 9_002_501);
        Assert.Equal(3819, mob.MAtkSpd);

        var use = await RunAttackSkillCastAsync(kit, rec, mob, Windstrike, 10);
        // Base hit 1000 ms: scaled 166 ms is floored to 500 ms (aCis beginCast).
        Assert.Equal(500, use.HitTimeMs);
        Assert.Equal(500, use.CastTimeMs);
    }

    [Fact]
    public async Task Npc_boss_might_wit70_raid_support_cast_scales_by_pspd_not_cspd()
    {
        var kutus = NpcCatalog.LoadDefault().Get(GreyclawKutus);
        var template = NpcCatalog.LoadDefault().Get(AntPatrol) with
        {
            CastSpeed = kutus.CastSpeed,
            AttackSpeed = kutus.AttackSpeed
        };
        var (kit, rec, mob) = SpawnMob(template, objectId: 9_002_502);
        var skill = new NpcAiSupportSkill(BossMight, 1, ReuseDelayMs: 0, Mp: 8, MpInitial: 0,
            AbnormalTimeSeconds: 120, AbnormalLevel: 99);
        mob.AiBuffSkills = [skill];
        mob.CurMp = mob.MaxMp;
        await kit.EnterAsync(x: mob.X + 10, y: mob.Y, z: mob.Z);

        rec.Calls.Clear();
        Assert.True(kit.World.CastNpcSupport(mob, mob, skill, "buff"));

        var use = rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse))
            .Select(c => Assert.IsType<MagicSkillUseMsg>(c[1]))
            .Single(m => m.SkillId == BossMight && m.CasterObjectId == mob.ObjectId);
        Assert.Equal(0, TestCatalogs.Game.Skills.Require(BossMight).MagicType);
        // Folded PAtkSpd (~410 for Ant Patrol dex), not capped Cspd (~1999): 1500×333/410 = 1218.
        Assert.Equal(1218, use.HitTimeMs);
        Assert.Equal(1218, use.CastTimeMs);
    }

    [Fact]
    public async Task Npc_soul_breaker_rank30_physical_attack_exact_hit_and_cast_ms()
    {
        const int level = 30;
        const int hit = 1409;
        const int cool = 391;
        var template = NpcCatalog.LoadDefault().Get(AntPatrol) with
        {
            AiSkills = [new NpcAiSkill(SoulBreaker, level)],
            MinSkillChance = 100,
            MaxSkillChance = 100
        };
        var (kit, rec, mob) = SpawnMob(template);

        var def = TestCatalogs.Game.Skills.Require(SoulBreaker);
        Assert.Equal(hit, def.HitTimeMsAt(level));
        Assert.Equal(cool, def.CoolTimeMsAt(level));

        var use = await RunAttackSkillCastAsync(kit, rec, mob, SoulBreaker, level);
        Assert.Equal(1687, use.HitTimeMs);
        // Separate hit/cool calcAtkSpd truncates per segment (2155), not on hit+cool sum (2156).
        Assert.Equal(2155, use.CastTimeMs);
    }

    [Fact]
    public async Task Npc_charged_spirit_magic_cast_applies_begin_cast_floor_on_high_cspd()
    {
        var kutus = NpcCatalog.LoadDefault().Get(GreyclawKutus);
        var template = NpcCatalog.LoadDefault().Get(AntPatrol) with
        {
            CastSpeed = kutus.CastSpeed,
            AiSkills = [new NpcAiSkill(Windstrike, 10)],
            MinSkillChance = 100,
            MaxSkillChance = 100
        };
        var (kit, rec, mob) = SpawnMob(template, objectId: 9_002_503);
        mob.NpcSpiritshotCharged = true;

        var use = await RunAttackSkillCastAsync(kit, rec, mob, Windstrike, 10);
        Assert.Equal(500, use.HitTimeMs);
        Assert.Equal(500, use.CastTimeMs);
    }

    /// <summary>
    /// Proves <see cref="ZoneEntity.NpcSpiritshotCharged"/> is read at cast start on the live NPC attack path,
    /// not only the 500 ms floor (high Cspd clamps charged and uncharged to the same hit time).
    /// </summary>
    [Fact]
    public async Task Npc_charged_spirit_shortens_magic_hit_through_npc_attack_cast_path()
    {
        var template = NpcCatalog.LoadDefault().Get(AntPatrol) with
        {
            AiSkills = [new NpcAiSkill(Windstrike, 1)],
            MinSkillChance = 100,
            MaxSkillChance = 100
        };
        Assert.Equal(4000, TestCatalogs.Game.Skills.Require(Windstrike).HitTimeMsAt(1));

        var (kitPlain, recPlain, mobPlain) = SpawnMob(template, objectId: 9_002_504);
        Assert.False(mobPlain.NpcSpiritshotCharged);
        var plain = await RunAttackSkillCastAsync(kitPlain, recPlain, mobPlain, Windstrike, 1);

        var (kitCharged, recCharged, mobCharged) = SpawnMob(template, objectId: 9_002_505);
        mobCharged.NpcSpiritshotCharged = true;
        var charged = await RunAttackSkillCastAsync(kitCharged, recCharged, mobCharged, Windstrike, 1);

        Assert.True(plain.HitTimeMs > 500, $"uncharged hit must sit above floor, got {plain.HitTimeMs}");
        Assert.True(charged.HitTimeMs > 500, $"charged hit must sit above floor, got {charged.HitTimeMs}");
        Assert.Equal(4000, plain.HitTimeMs);
        Assert.Equal(2800, charged.HitTimeMs);
        Assert.True(charged.HitTimeMs < plain.HitTimeMs);
    }
}