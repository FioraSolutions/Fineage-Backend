using System.Text.Json;
using Fineage.Game;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Geo;
using Fineage.Zone.Net;
using Fineage.Zone.Npcs;
using Fineage.Zone.Spawns;
using Fineage.Zone.Tests.Support;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// FIN-1058 PR A: mob ATTACK-skill cast range filtering and damage-skill debuff land on the barrier path
/// (<see cref="ZoneWorld.AcisSkillReflect" /> / aCis <c>Mdam.java</c> <c>hasEffects</c>).
/// </summary>
public sealed class ZoneMobOffensiveSkillCombatAiTests
{
    const int AntPatrol = 20084;
    const int NpcWindstrike = 4001;
    const int AuraFlare = 1231;
    const int MobObjectId = 9_001_058;

    static readonly JsonDocument DebuffGoldens = JsonDocument.Parse(
        File.ReadAllText(Path.Combine(RepoRoot(), "data", "acis-debuff-land-goldens.json")));

    sealed class AlwaysRoll : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
        public override double NextDouble() => 0d;
    }

    sealed class NeverLandDebuffRandom : Random
    {
        public override int Next(int maxValue) => maxValue > 0 ? maxValue - 1 : 0;
        public override int Next(int minValue, int maxValue) => maxValue > minValue ? maxValue - 1 : minValue;
    }

    static SkillStatFunc ReflectMagic100 => new(CombatStat.ReflectSkillMagic, 'a', [100]);

    static (NetTestKit Kit, NetBridgeRecorder Recorder, ZoneEntity Mob) SpawnMob(
        NpcTemplate template, Random combatRandom, int objectId = MobObjectId)
    {
        var row = SpawnCatalog.FromTemplate(objectId, template, 20_000, 20_000, -3400, heading: 0);
        var kit = new NetTestKit(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                ["mobai"] = new("mobai", true, [row])
            }),
            "mobai",
            geo: GeoEngine.Empty,
            combatRandom: combatRandom);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        Assert.True(kit.World.TryGetEntityById(objectId, out var mob));
        return (kit, rec, mob);
    }

    static async Task RunMobAttackThinkAsync(NetTestKit kit, ZoneEntity mob, ZoneEntity victim)
    {
        kit.World.SetAggroTarget(mob, victim.ObjectId);
        mob.NextMobAttackMs = 0;
        mob.CastingUntilMs = 0;
        mob.PendingHit = null;
        mob.CurMp = mob.MaxMp = 10_000;
        mob.Heading = ZoneCombat.HeadingFrom(mob.X, mob.Y, victim.X, victim.Y);
        kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + 100);
        await kit.World.RunCombatTickAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Mob_offensive_debuff_nuke_lands_abnormal_once_after_damage_hit()
    {
        var template = NpcCatalog.LoadDefault().Get(AntPatrol) with
        {
            AiSkills = [new NpcAiSkill(AuraFlare, 1)],
            MinSkillChance = 100,
            MaxSkillChance = 100,
            MAtk = 600,
            Level = 80,
        };
        var (kit, rec, mob) = SpawnMob(template, new AlwaysLandCombatRandom());
        var (_, player) = await kit.EnterAsync(classId: 10, race: 0, level: 80, x: mob.X - 40, y: mob.Y, z: mob.Z);
        player.MaxHp = player.CurHp = 50_000;

        await RunMobAttackThinkAsync(kit, mob, player);
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse)));

        int hitMs = kit.Game.Skills.Require(AuraFlare).HitTimeMsAt(1);
        kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + hitMs + 500);
        await kit.World.RunCombatTickAsync(CancellationToken.None);

        int debuffRows = player.Abnormals.Count(a => a.Id == AuraFlare);
        Assert.Equal(1, debuffRows);
    }

    [Fact]
    public async Task Mob_offensive_debuff_resists_when_acis_land_roll_fails()
    {
        double expectedChance = DebuffGoldens.RootElement.GetProperty("cases").EnumerateArray()
            .First(c => c.GetProperty("name").GetString() == "4038_npc_vs_player80_lvl1")
            .GetProperty("expectedChance").GetDouble();
        Assert.True(expectedChance is > 0 and < 100,
            $"golden land chance must drive resist test, not implementation constants (got {expectedChance})");

        var template = NpcCatalog.LoadDefault().Get(AntPatrol) with
        {
            AiSkills = [new NpcAiSkill(AuraFlare, 1)],
            MinSkillChance = 100,
            MaxSkillChance = 100,
            MAtk = 120,
            Level = 36,
        };
        var (kit, _, mob) = SpawnMob(template, new NeverLandDebuffRandom());
        var (_, player) = await kit.EnterAsync(classId: 10, race: 0, level: 80, x: mob.X - 40, y: mob.Y, z: mob.Z);
        player.MaxHp = player.CurHp = 50_000;

        await RunMobAttackThinkAsync(kit, mob, player);
        int hitMs = kit.Game.Skills.Require(AuraFlare).HitTimeMsAt(1);
        kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + hitMs + 500);
        await kit.World.RunCombatTickAsync(CancellationToken.None);

        Assert.DoesNotContain(player.Abnormals, a => a.Id == AuraFlare);
    }

    [Fact]
    public async Task Mob_offensive_debuff_reflect_succeed_lands_on_caster_not_player()
    {
        var template = NpcCatalog.LoadDefault().Get(AntPatrol) with
        {
            AiSkills = [new NpcAiSkill(AuraFlare, 1)],
            MinSkillChance = 100,
            MaxSkillChance = 100,
            MAtk = 600,
            Level = 80,
        };
        var (kit, _, mob) = SpawnMob(template, new AlwaysLandCombatRandom());
        var (_, player) = await kit.EnterAsync(classId: 10, race: 0, level: 80, x: mob.X - 40, y: mob.Y, z: mob.Z);
        player.MaxHp = player.CurHp = 50_000;
        player.TestCombatFuncs = [ReflectMagic100];

        await RunMobAttackThinkAsync(kit, mob, player);
        int hitMs = kit.Game.Skills.Require(AuraFlare).HitTimeMsAt(1);
        kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + hitMs + 500);
        await kit.World.RunCombatTickAsync(CancellationToken.None);

        Assert.Contains(mob.Abnormals, a => a.Id == AuraFlare);
        Assert.DoesNotContain(player.Abnormals, a => a.Id == AuraFlare);
    }

    [Fact]
    public async Task Mob_skips_attack_skill_beyond_cast_range_and_chases_instead_of_casting()
    {
        var template = NpcCatalog.LoadDefault().Get(AntPatrol) with
        {
            AiSkills = [new NpcAiSkill(NpcWindstrike, 10)],
            MinSkillChance = 100,
            MaxSkillChance = 100,
        };
        var (kit, rec, mob) = SpawnMob(template, new AlwaysRoll());
        var (_, player) = await kit.EnterAsync(classId: 0, race: 0, x: mob.X - 2_000, y: mob.Y, z: mob.Z);
        player.MaxHp = player.CurHp = 50_000;

        int startX = mob.X;
        await RunMobAttackThinkAsync(kit, mob, player);

        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse)));
        Assert.True(mob.Chasing || mob.X != startX,
            "mob must chase or move toward target when every attack skill is out of cast range");
    }

    [Fact]
    public async Task Mob_casts_attack_skill_when_target_within_cast_range()
    {
        var template = NpcCatalog.LoadDefault().Get(AntPatrol) with
        {
            AiSkills = [new NpcAiSkill(NpcWindstrike, 10)],
            MinSkillChance = 100,
            MaxSkillChance = 100,
        };
        var (kit, rec, mob) = SpawnMob(template, new AlwaysRoll());
        var (_, player) = await kit.EnterAsync(classId: 0, race: 0, x: mob.X - 40, y: mob.Y, z: mob.Z);
        player.MaxHp = player.CurHp = 50_000;

        await RunMobAttackThinkAsync(kit, mob, player);

        Assert.Contains(
            rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse))
                .Select(c => Assert.IsType<MagicSkillUseMsg>(c[1])),
            m => m.SkillId == NpcWindstrike && m.CasterObjectId == mob.ObjectId);
    }

    static string RepoRoot() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
}