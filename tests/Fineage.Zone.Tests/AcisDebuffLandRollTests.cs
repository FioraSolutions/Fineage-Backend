using System.Text.Json;
using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Skills;
using Fineage.Zone.Combat;
using Fineage.Zone.Npcs;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis debuff land rolls: threshold math and <see cref="ZoneWorld.TestRollDebuffLand"/> E2E.</summary>
public sealed class AcisDebuffLandRollTests
{
    static readonly JsonDocument Goldens = JsonDocument.Parse(
        File.ReadAllText(Path.Combine(RepoRoot(), "data", "acis-debuff-land-goldens.json")));

    sealed class Scripted(int roll) : Random
    {
        public override int Next(int maxValue) => roll;
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(0, 1, false)]
    [InlineData(-3, 0, false)]
    [InlineData(1, 0, true)]
    [InlineData(6.49, 6, true)]
    [InlineData(6.49, 7, false)]
    [InlineData(50, 49, true)]
    [InlineData(50, 50, false)]
    [InlineData(99, 98, true)]
    [InlineData(99, 99, false)]
    public void Roll_matches_acis_threshold(double chancePercent, int roll, bool expected) =>
        Assert.Equal(expected, ZoneCombat.RollAcisDebuffLand(new Scripted(roll), chancePercent));

    [Fact]
    public void Oracle_roll_cases_match_csharp_roll()
    {
        if (!Goldens.RootElement.TryGetProperty("rollCases", out var rollCases))
            return;
        foreach (var c in rollCases.EnumerateArray())
        {
            string name = c.GetProperty("name").GetString()!;
            double rate = c.GetProperty("rate").GetDouble();
            int roll = c.GetProperty("roll").GetInt32();
            bool expected = c.GetProperty("lands").GetBoolean();
            bool actual = ZoneCombat.RollAcisDebuffLand(new Scripted(roll), rate);
            Assert.True(expected == actual, $"{name}: rate={rate} roll={roll} expected {expected} got {actual}");
        }
    }

    sealed class ScriptedRandom(params int[] values) : Random
    {
        int _i;
        public override int Next(int maxExclusive)
        {
            if (_i >= values.Length)
                return 0;
            return Math.Clamp(values[_i++], 0, Math.Max(1, maxExclusive) - 1);
        }
    }

    static (ZoneWorld World, ZoneEntity Caster, ZoneEntity Target) Bench(
        Random? combatRandom = null,
        double targetMDef = 300,
        int targetNpcId = 20001,
        string targetNpcType = "Monster")
    {
        var game = GameData.LoadDefault();
        var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate,
            game: game,
            combatRandom: combatRandom ?? new Random(1)));
        var caster = new ZoneEntity
        {
            ObjectId = 10,
            Kind = ZoneEntityKind.Player,
            ClassId = 0,
            Level = 80,
            X = 100,
            Y = 100,
            Z = 0,
            Inventory = new PlayerInventory(game.Items),
        };
        world.PlaceEntity(caster);
        var target = new ZoneEntity
        {
            ObjectId = 11,
            Kind = ZoneEntityKind.Npc,
            NpcId = targetNpcId,
            NpcType = targetNpcType,
            Level = 80,
            MDef = targetMDef,
            MAtk = 200,
            MaxHp = 500,
            CurHp = 500,
            X = 110,
            Y = 100,
            Z = 0,
        };
        world.PlaceEntity(target);
        return (world, caster, target);
    }

    static SkillDefinition DualRollSkill() =>
        new(99_001, "DualRoll", false, "A2", "ONE", 600, 1000, 30, true,
            [new SkillLevelData(1, 10, 0, magicLevel: 70)])
        {
            EffectPower = 80,
            EffectType = "DEBUFF",
            LevelDepend = 0,
            MagicType = 1,
            BasicProperty = "MEN",
            ActivateRate = 80,
            LandEffectTemplates =
            [
                new AcisLandEffectTemplate("sleep", "80", "SLEEP", 80, "SLEEP"),
                new AcisLandEffectTemplate("root", "80", "ROOT", 80, "ROOT"),
            ],
        };

    static SkillDefinition SimpleDebuffSkill() =>
        new(99_002, "Simple", false, "A2", "ONE", 600, 1000, 30, true,
            [new SkillLevelData(1, 10, 0, magicLevel: 70)])
        {
            EffectPower = 80,
            EffectType = "DEBUFF",
            LevelDepend = 1,
            MagicType = 1,
            BasicProperty = "MEN",
            ActivateRate = 80,
        };

    [Fact]
    public void Skill_roll_passes_effect_roll_fails()
    {
        var (world, caster, target) = Bench(combatRandom: new ScriptedRandom(5, 99));
        var skill = DualRollSkill();
        Assert.True(skill.TryLevelData(1, out var lv));
        Assert.False(world.TestRollDebuffLand(caster, target, skill, lv, out _));
    }

    [Fact]
    public void Effect_roll_passes_when_skill_roll_skipped()
    {
        var (world, caster, target) = Bench(combatRandom: new ScriptedRandom(5));
        var skill = SimpleDebuffSkill();
        Assert.True(skill.TryLevelData(1, out var lv));
        Assert.True(world.TestRollDebuffLand(caster, target, skill, lv, out _));
    }

    [Fact]
    public void Two_effect_templates_each_get_independent_roll()
    {
        var (world, caster, target) = Bench(combatRandom: new ScriptedRandom(5, 5, 99));
        var skill = DualRollSkill();
        Assert.True(skill.TryLevelData(1, out var lv));
        Assert.False(world.TestRollDebuffLand(caster, target, skill, lv, out _));
    }

    [Fact]
    public void Cubic_land_ignores_owner_bss()
    {
        var (world, caster, target) = Bench();
        caster.EffectSpiritshotCharge = 2;
        double ownerBssBefore = caster.EffectSpiritshotCharge;
        var skill = SimpleDebuffSkill();
        Assert.True(skill.TryLevelData(1, out var lv));
        world.TestRollDebuffLand(caster, target, skill, lv, out var withBss, debuffMAtkOverride: 45);
        world.TestRollDebuffLand(caster, target, skill, lv, out var noBss, debuffMAtkOverride: 45);
        Assert.Equal(withBss, noBss, 3);
        Assert.True(withBss > 0);
        Assert.Equal(2, ownerBssBefore);
        Assert.Equal(2, caster.EffectSpiritshotCharge);
    }

    [Fact]
    public void Npc_plain_spiritshot_does_not_change_land_chance()
    {
        var (world, _, target) = Bench();
        var npc = new ZoneEntity
        {
            ObjectId = 12,
            Kind = ZoneEntityKind.Npc,
            NpcId = 20002,
            NpcType = "Monster",
            Level = 36,
            MAtk = 120,
            MDef = 1,
            NpcSpiritshotCharged = false,
            MaxHp = 500,
            CurHp = 500,
            X = 100,
            Y = 100,
            Z = 0,
        };
        world.PlaceEntity(npc);
        var skill = SimpleDebuffSkill();
        Assert.True(skill.TryLevelData(1, out var lv));
        world.TestRollDebuffLand(npc, target, skill, lv, out var plain, testRng: new Random(42));
        npc.NpcSpiritshotCharged = true;
        world.TestRollDebuffLand(npc, target, skill, lv, out var charged, testRng: new Random(42));
        Assert.Equal(plain, charged, 3);
    }

    [Fact]
    public void Summon_beast_bss_raises_land_chance_vs_plain()
    {
        var (world, _, target) = Bench(targetMDef: 200);
        var summon = new ZoneEntity
        {
            ObjectId = 13,
            Kind = ZoneEntityKind.Npc,
            NpcId = 12077,
            NpcType = "Monster",
            Level = 80,
            MAtk = 200,
            MaxHp = 500,
            CurHp = 500,
            X = 100,
            Y = 100,
            Z = 0,
        };
        world.PlaceEntity(summon);
        var skill = SimpleDebuffSkill();
        Assert.True(skill.TryLevelData(1, out var lv));
        summon.EffectSpiritshotCharge = 0;
        world.TestRollDebuffLand(summon, target, skill, lv, out var plain);
        summon.EffectSpiritshotCharge = 2;
        world.TestRollDebuffLand(summon, target, skill, lv, out var bss);
        Assert.True(bss > plain, $"BSS {bss} vs plain {plain}");
    }

    [Fact]
    public void Npc_target_uses_template_men_from_catalog()
    {
        var tpl = NpcCatalog.LoadDefault().Get(12077);
        Assert.Equal(25, tpl.Men);
        var (world, caster, _) = Bench();
        var wolf = new ZoneEntity
        {
            ObjectId = 20,
            Kind = ZoneEntityKind.Npc,
            NpcId = 12077,
            NpcType = "Pet",
            Level = 80,
            MDef = 300,
            MaxHp = 500,
            CurHp = 500,
            X = 120,
            Y = 100,
            Z = 0,
        };
        var gremlin = new ZoneEntity
        {
            ObjectId = 21,
            Kind = ZoneEntityKind.Npc,
            NpcId = 20001,
            NpcType = "Monster",
            Level = 80,
            MDef = 300,
            MaxHp = 500,
            CurHp = 500,
            X = 130,
            Y = 100,
            Z = 0,
        };
        world.PlaceEntity(wolf);
        world.PlaceEntity(gremlin);
        var skill = SimpleDebuffSkill();
        Assert.True(skill.TryLevelData(1, out var lv));
        world.TestRollDebuffLand(caster, wolf, skill, lv, out var men25Chance);
        world.TestRollDebuffLand(caster, gremlin, skill, lv, out var defaultMenChance);
        Assert.True(men25Chance < defaultMenChance,
            $"MEN 25 ({men25Chance}) should resist more than default MEN {NpcCatalog.DefaultMen} ({defaultMenChance})");
    }

    [Fact]
    public void Missing_mdef_refuses_land()
    {
        var (world, caster, target) = Bench(targetMDef: 0);
        target.MDef = 0;
        var skill = SimpleDebuffSkill();
        Assert.True(skill.TryLevelData(1, out var lv));
        Assert.False(world.TestRollDebuffLand(caster, target, skill, lv, out var chance));
        Assert.Equal(0, chance);
    }

    [Fact]
    public void Raid_debuff_only_on_permille_one_mdot_always()
    {
        var (world, caster, target) = Bench(targetNpcType: "RaidBoss");
        var skill = SimpleDebuffSkill();
        Assert.True(skill.TryLevelData(1, out var lv));
        Assert.False(world.TestRollDebuffLand(caster, target, skill, lv, out _, raidRollOverride: 2));
        Assert.True(world.TestRollDebuffLand(caster, target, skill, lv, out _, raidRollOverride: 1,
            testRng: new ScriptedRandom(5)));

        var mdot = new SkillDefinition(99_003, "Mdot", false, "A2", "ONE", 600, 1000, 30, true,
            [new SkillLevelData(1, 10, 0, magicLevel: 70)])
        {
            EffectPower = 80,
            EffectType = "MDOT",
            LevelDepend = 1,
            MagicType = 1,
            BasicProperty = "MEN",
            ActivateRate = 80,
        };
        Assert.True(mdot.TryLevelData(1, out var mdotLv));
        Assert.True(world.TestRollDebuffLand(caster, target, mdot, mdotLv, out _, raidRollOverride: 999,
            testRng: new ScriptedRandom(5)));
    }

    [Fact]
    public void Server_force_apply_skills_always_land()
    {
        var (world, caster, target) = Bench(combatRandom: new ScriptedRandom(99));
        var game = GameData.LoadDefault();
        foreach (int sid in new[] { 4215, 4515, 4140 })
        {
            var tpl = game.Skills.Find(sid);
            Assert.NotNull(tpl);
            Assert.True(tpl!.TryLevelData(1, out var lv));
            Assert.True(world.TestRollDebuffLand(caster, target, tpl, lv, out _));
        }
    }

    [Fact]
    public void Fractional_rate_8_point_2_roll_8_lands_9_fails()
    {
        Assert.True(ZoneCombat.RollAcisDebuffLand(new ScriptedRandom(8), 8.2));
        Assert.False(ZoneCombat.RollAcisDebuffLand(new ScriptedRandom(9), 8.2));
    }

    static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && dir != null; i++)
        {
            if (File.Exists(Path.Combine(dir, "data", "acis-debuff-land-goldens.json")))
                return dir;
            dir = Directory.GetParent(dir)?.FullName;
        }
        throw new FileNotFoundException("repo root");
    }
}