using Fineage.Accounts;
using Fineage.Game;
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
/// Mobius NPC cast speed: base 333 × WIT (<c>FuncMAtkSpeed</c>), capped at <c>MAX_MATK_SPEED</c> 1999 on wire and in combat.
/// Support/attack skill timing follows <c>magicType</c> (Cspd / Pspd / unscaled).
/// </summary>
public sealed class NpcCastSpeedTests
{
    const int GreyclawKutus = 25001;
    const int BossObjectId = 9_002_501;
    const int DanceOfConcentration = 276; // static bucket in datapack, still applies mAtkSpd func via abnormal
    const int SummonKat = 1111;
    const int CrystalD = 1458;
    const int X = 46045, Y = 41251, Z = -3440;

    static readonly NpcCatalog Catalog = NpcCatalog.LoadDefault();

    [Fact]
    public void Gremlin_template_folded_cast_speed_matches_mobius_wit_20()
    {
        var gremlin = Catalog.Get(20001);
        Assert.Equal(ZoneCombat.MobiusBaseCastSpeed, gremlin.CastSpeed);
    }

    [Fact]
    public void Wit_43_npc_carries_folded_cast_speed_not_default()
    {
        var template = Catalog.Get(29045); // Frintezza — explicit wit 43 in npcs.json
        Assert.Equal(1022, template.CastSpeed);
    }

    [Fact]
    public void Greyclaw_kutus_wit_70_fold_exceeds_cap_before_wire()
    {
        var kutus = Catalog.Get(GreyclawKutus);
        Assert.True(kutus.CastSpeed > ZoneCombat.MaxMAtkSpeed);
        Assert.Equal(3819, kutus.CastSpeed);
    }

    [Fact]
    public void Wit_70_raid_boss_pipeline_caps_mAtkSpd_on_EntitySpawn()
    {
        var template = Catalog.Get(GreyclawKutus);
        var row = SpawnCatalog.FromTemplate(BossObjectId, template, 12_000, 12_000, -3400, heading: 0);
        Assert.Equal(template.CastSpeed, row.CastSpeed);

        var kit = new NetTestKit(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                ["raidcast"] = new("raidcast", true, [row])
            }),
            "raidcast",
            geo: GeoEngine.Empty);
        Assert.True(kit.World.TryGetEntityById(BossObjectId, out var entity));
        Assert.Equal(row.CastSpeed, entity.MAtkSpd);

        var spawn = NetEnterWorldProjector.BuildNpcSpawn(entity, new EntityId(BossObjectId, 1));
        Assert.Equal(ZoneCombat.MaxMAtkSpeed, spawn.MAtkSpd);

        var roundTrip = NetCodec.DecodeEntitySpawn(NetCodec.EncodeEntitySpawn(spawn));
        Assert.Equal(ZoneCombat.MaxMAtkSpeed, roundTrip.MAtkSpd);
    }

    [Fact]
    public void Npc_presence_capture_applies_cap_on_fallback_and_stored_values()
    {
        var entity = new ZoneEntity
        {
            ObjectId = 60474,
            Kind = ZoneEntityKind.Npc,
            Name = "Greyclaw Kutus",
            NpcId = GreyclawKutus,
            MaxHp = 100,
            CurHp = 100,
            PAtkSpd = Catalog.Get(GreyclawKutus).AttackSpeed,
            MAtkSpd = Catalog.Get(GreyclawKutus).CastSpeed
        };
        var capture = NetEnterWorldProjector.CaptureNpcPresence(entity, new EntityId(60474, 1));
        Assert.Equal(ZoneCombat.MaxMAtkSpeed, capture.MAtkSpd);
    }

    [Fact]
    public void Magic_npc_skill_cast_scales_with_cspd_not_pAtkSpd()
    {
        const int hit = 1000, cool = 500, pSpd = 400;
        int cSpdBase = ZoneCombat.MobiusBaseCastSpeed;
        int cSpdFast = 666;

        var baseline = ZoneCombat.NpcSkillCastTimes(magicType: 1, hit, cool, cSpdBase, pSpd);
        var scaled = ZoneCombat.NpcSkillCastTimes(magicType: 1, hit, cool, cSpdFast, pSpd);
        var pSpdOnly = ZoneCombat.NpcSkillCastTimes(magicType: 1, hit, cool, cSpdBase, pAtkSpd: 150);

        Assert.NotEqual(baseline.HitMs, scaled.HitMs);
        Assert.Equal(
            ZoneCombat.SkillCast(hit, cool, magic: true, cSpdFast, pSpd).HitMs,
            scaled.HitMs);
        Assert.Equal(baseline.HitMs, pSpdOnly.HitMs);
    }

    [Fact]
    public void Physical_npc_support_skill_uses_pAtkSpd_ignoring_high_cspd()
    {
        const int hit = 1000, cool = 800;
        int slowP = 200, fastP = 500;
        int raidCspd = ZoneCombat.MaxMAtkSpeed;

        var slow = ZoneCombat.NpcSkillCastTimes(magicType: 0, hit, cool, raidCspd, slowP);
        var fast = ZoneCombat.NpcSkillCastTimes(magicType: 0, hit, cool, raidCspd, fastP);
        Assert.True(fast.HitMs < slow.HitMs);
        Assert.Equal(
            ZoneCombat.SkillCast(hit, cool, magic: false, raidCspd, fastP).CastMs,
            fast.CastMs);
    }

    [Fact]
    public void Static_npc_support_skill_ignores_both_speed_stats()
    {
        const int hit = 1200, cool = 400;
        int cspd = ZoneCombat.MaxMAtkSpeed, pspd = 500;
        var once = ZoneCombat.NpcSkillCastTimes(magicType: 2, hit, cool, cspd, pspd);
        var again = ZoneCombat.NpcSkillCastTimes(magicType: 2, hit, cool, mAtkSpd: 100, pAtkSpd: 100);
        Assert.Equal(once, again);
        Assert.Equal(hit + cool, once.CastMs);
    }

    [Fact]
    public void Npc_support_skills_json_magicType_matches_mobius_buckets()
    {
        var game = GameData.LoadDefault();
        Assert.Equal(1, game.Skills.Require(4046).MagicType); // Sleep
        Assert.Equal(1, game.Skills.Require(4065).MagicType); // NPC Heal
        Assert.Equal(0, game.Skills.Require(4075).MagicType); // Shock
        Assert.Equal(0, game.Skills.Require(4173).MagicType); // BOSS Might
        Assert.Equal(2, game.Skills.Require(5123).MagicType); // Maximum Defense (static)
    }

    [Fact]
    public void CaptureNpcPresence_falls_back_to_base_when_entity_cast_speed_unset()
    {
        var entity = new ZoneEntity
        {
            ObjectId = 1,
            Kind = ZoneEntityKind.Npc,
            Name = "Door",
            NpcId = 0,
            MaxHp = 1,
            CurHp = 1
        };
        var capture = NetEnterWorldProjector.CaptureNpcPresence(entity, new EntityId(1, 0));
        Assert.Equal(ZoneCombat.MobiusBaseCastSpeed, capture.MAtkSpd);
    }

    [Fact]
    public async Task SummonInfo_cast_spd_reflects_cast_speed_abnormal()
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, clock: () => clock.Now, geo: GeoEngine.Empty);
        var owner = await bench.EnterAsync("caller", "Caller",
            [new StoredItem(57, 1000, -1), new StoredItem(CrystalD, 10, -1)],
            level: 40, x: X, y: Y, z: Z);
        owner.Player.KnownSkills[SummonKat] = 1;
        owner.Player.CurMp = owner.Player.MaxMp = 2000;
        bench.Rec.Calls.Clear();

        Assert.Null(await bench.World.TrySkillUseAsync(owner.Session, SummonKat, 0, CancellationToken.None));
        bench.World.ResolvePendingHitNow(owner.Player);
        var kat = bench.World.SummonOfOnStep(owner.Player);
        Assert.NotNull(kat);

        int baseline = bench.World.NpcMAtkSpd(kat!);
        Assert.Equal(ZoneCombat.MobiusBaseCastSpeed, baseline);
        var infoAtSpawn = (SummonInfoNetMsg)bench.Rec.Of(nameof(IWorldEventPublisher.FanoutSummonInfo)).Last()[1]!;
        Assert.Equal(baseline, infoAtSpawn.CastSpd);

        var dance = bench.Game.Skills.Require(DanceOfConcentration);
        Assert.True(dance.TryLevelData(1, out var levelData));
        Assert.True(bench.World.ApplyAbnormalFromSkill(dance, levelData, kat!, force: true));
        int buffed = bench.World.NpcMAtkSpd(kat!);
        Assert.True(buffed > baseline);

        bench.Rec.Calls.Clear();
        kat!.Summon!.TargetId = 9_999_999; // ThinkSummon clears invalid targets and refreshes SummonInfo (Mobius-style).
        bench.World.AdvanceSummons();
        var infoAfterBuff = (SummonInfoNetMsg)bench.Rec.Of(nameof(IWorldEventPublisher.FanoutSummonInfo)).Last()[1]!;
        Assert.Equal(buffed, infoAfterBuff.CastSpd);
        Assert.True(infoAfterBuff.CastSpd > infoAtSpawn.CastSpd);
    }
}