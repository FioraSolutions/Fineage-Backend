using System.Text.Json;
using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Services;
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

    internal sealed class ScriptedRandom(params int[] values) : Random
    {
        int _i;
        public override int Next(int maxExclusive)
        {
            if (_i >= values.Length)
                throw new InvalidOperationException(
                    $"ScriptedRandom exhausted after {values.Length} roll(s); an extra debuff land roll ran");
            return Math.Clamp(values[_i++], 0, Math.Max(1, maxExclusive) - 1);
        }
    }

    /// <summary>Cubic debuff land: <c>calcSkillReflect</c> then one land roll (aCis <c>calcCubicSkillSuccess</c>, PR #1536).</summary>
    internal static ScriptedRandom CubicDebuffLandRng(int landRoll) => new(0, landRoll);

    sealed class ThrowOnSecondRng(int firstRoll = 5) : Random
    {
        int _calls;
        public override int Next(int maxExclusive)
        {
            if (++_calls > 1)
                throw new InvalidOperationException("extra debuff land RNG roll");
            return Math.Clamp(firstRoll, 0, Math.Max(1, maxExclusive) - 1);
        }
    }

    internal static (ZoneWorld World, ZoneEntity Caster, ZoneEntity Target) Bench(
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

    static SkillDefinition SkillPlusOneEffectRoll() =>
        new(99_005, "SkillPlusEffect", false, "A2", "ONE", 600, 1000, 30, true,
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
                new AcisLandEffectTemplate("root", "80", "ROOT", 80, "ROOT"),
            ],
        };

    [Fact]
    public void Skill_roll_with_two_effects_fails_when_applied_effect_roll_fails()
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
        var game = GameData.LoadDefault();
        var (world, caster, target) = Bench(combatRandom: new ScriptedRandom(5, 99));
        var skill = game.Skills.Find(101);
        Assert.NotNull(skill);
        Assert.True(skill!.TryLevelData(1, out var lv));
        Assert.False(world.TestRollDebuffLand(caster, target, skill, lv, out _));
    }

    [Theory]
    [InlineData(101)]
    [InlineData(342)]
    [InlineData(361)]
    public void Multi_abnormal_skill_lands_with_skill_and_effect_rolls_both_zero(int skillId)
    {
        var game = GameData.LoadDefault();
        var tpl = game.Skills.Find(skillId);
        Assert.NotNull(tpl);
        var (world, caster, target) = Bench();
        Assert.True(tpl!.TryLevelData(1, out var lv));
        var rng = new CountingRng(0);
        Assert.True(world.TestRollDebuffLand(caster, target, tpl, lv, out _, testRng: rng));
        Assert.Equal(2, rng.LandRollCount);
    }

    [Theory]
    [InlineData(101)]
    [InlineData(342)]
    [InlineData(361)]
    public void Multi_abnormal_skill_fails_when_applied_effect_roll_fails_even_if_other_would_land(int skillId)
    {
        var game = GameData.LoadDefault();
        var tpl = game.Skills.Find(skillId);
        Assert.NotNull(tpl);
        var (world, caster, target) = Bench();
        Assert.True(tpl!.TryLevelData(1, out var lv));
        Assert.False(world.TestRollDebuffLand(caster, target, tpl, lv, out _, testRng: new ScriptedRandom(0, 99)));
    }

    [Fact]
    public void Cubic_land_ignores_owner_bss()
    {
        var (world, caster, target) = Bench();
        var skill = SimpleDebuffSkill();
        Assert.True(skill.TryLevelData(1, out var lv));
        caster.EffectSpiritshotCharge = 2;
        world.TestRollDebuffLand(caster, target, skill, lv, out var withBss, debuffMAtkOverride: 45);
        caster.EffectSpiritshotCharge = 0;
        world.TestRollDebuffLand(caster, target, skill, lv, out var noBss, debuffMAtkOverride: 45);
        Assert.Equal(withBss, noBss, 3);
        Assert.Equal(0, caster.EffectSpiritshotCharge);
    }

    [Theory]
    [InlineData(4038)]
    [InlineData(1206)]
    public void Catalog_debuff_skills_roll_exactly_once(int skillId)
    {
        var game = GameData.LoadDefault();
        var tpl = game.Skills.Find(skillId);
        Assert.NotNull(tpl);
        Assert.True(tpl!.TryLevelData(1, out var lv));
        var (world, caster, target) = Bench(targetMDef: 400);
        ZoneEntity? npc = null;
        if (skillId == 4038)
        {
            npc = new ZoneEntity
            {
                ObjectId = 50,
                Kind = ZoneEntityKind.Npc,
                NpcId = 20002,
                NpcType = "Monster",
                Level = 36,
                MAtk = 120,
                MaxHp = 500,
                CurHp = 500,
                X = 100,
                Y = 100,
                Z = 0,
            };
            world.PlaceEntity(npc);
            caster = npc;
        }
        target.Level = 80;
        Assert.True(world.TestRollDebuffLand(caster, target, tpl, lv, out _, testRng: new ScriptedRandom(0)));
    }

    [Theory]
    [InlineData("POISON")]
    [InlineData("ROOT")]
    public void Queen_ant_ring_lowers_land_chance(string effectType)
    {
        var game = GameData.LoadDefault();
        var (world, caster, target) = Bench();
        var naked = new ZoneEntity
        {
            ObjectId = 30,
            Kind = ZoneEntityKind.Player,
            ClassId = 0,
            Level = 80,
            Inventory = new PlayerInventory(game.Items),
            MDef = 300,
            X = 110,
            Y = 100,
            Z = 0,
        };
        var ringed = new ZoneEntity
        {
            ObjectId = 31,
            Kind = ZoneEntityKind.Player,
            ClassId = 0,
            Level = 80,
            Inventory = new PlayerInventory(game.Items),
            MDef = 300,
            X = 112,
            Y = 100,
            Z = 0,
        };
        world.PlaceEntity(naked);
        world.PlaceEntity(ringed);
        ringed.Inventory.Equip(ringed.Inventory.Add(6660));
        world.RefreshGearSkills(ringed);
        var skill = new SkillDefinition(99_010, "RingTest", false, "A2", "ONE", 600, 1000, 30, true,
            [new SkillLevelData(1, 10, 0, magicLevel: 70)])
        {
            EffectPower = 80,
            EffectType = effectType,
            LevelDepend = 1,
            MagicType = 1,
            BasicProperty = "MEN",
            ActivateRate = 80,
        };
        Assert.True(skill.TryLevelData(1, out var lv));
        world.TestRollDebuffLand(caster, naked, skill, lv, out var bareChance);
        world.TestRollDebuffLand(caster, ringed, skill, lv, out var ringChance);
        Assert.True(bareChance > ringChance,
            $"{effectType}: bare {bareChance} should exceed Queen Ant ring {ringChance}");
    }

    [Fact]
    public void Elemental_skills_import_acis_element_and_resist_lowers_multiplier()
    {
        var game = GameData.LoadDefault();
        var tpl = game.Skills.Find(1206);
        Assert.NotNull(tpl);
        var caster = new ZoneEntity { ObjectId = 1, Kind = ZoneEntityKind.Player, Level = 80 };
        var target = new ZoneEntity { ObjectId = 2, Kind = ZoneEntityKind.Player, Level = 80 };
        var windRes = new CombatStatMods();
        windRes.Add(new SkillStatFunc(CombatStat.WindRes, 'a', [30]), 1);
        PlayerCombatStats Ps(ZoneEntity _) => default;
        double noRes = ZoneCombat.AcisElementalLandSqrtMultiplier(caster, target, "WIND", _ => CombatStatMods.None, Ps);
        double withRes = ZoneCombat.AcisElementalLandSqrtMultiplier(caster, target, "WIND", _ => windRes, Ps);
        Assert.Equal(1d, noRes, 5);
        Assert.True(withRes < noRes, $"30% wind res should lower multiplier: noRes={noRes} withRes={withRes}");
    }

    [Fact]
    public void Elemental_golden_no_resistance_multiplier_is_one()
    {
        var caster = new ZoneEntity { ObjectId = 1, Kind = ZoneEntityKind.Player, Level = 80 };
        var target = new ZoneEntity { ObjectId = 2, Kind = ZoneEntityKind.Player, Level = 80 };
        PlayerCombatStats Ps(ZoneEntity _) => default;
        double factor = ZoneCombat.AcisElementalLandSqrtMultiplier(caster, target, "WATER", _ => CombatStatMods.None, Ps);
        Assert.Equal(1d, factor, 5);
    }

    [Fact]
    public void Elemental_npc_target_uses_stat_mods_for_resistance()
    {
        var caster = new ZoneEntity { ObjectId = 1, Kind = ZoneEntityKind.Player, Level = 80 };
        var target = new ZoneEntity { ObjectId = 2, Kind = ZoneEntityKind.Npc, NpcId = 20001, Level = 80 };
        var windRes = new CombatStatMods();
        windRes.Add(new SkillStatFunc(CombatStat.WindRes, 'a', [30]), 1);
        PlayerCombatStats Ps(ZoneEntity _) => default;
        double noRes = ZoneCombat.AcisElementalLandSqrtMultiplier(caster, target, "WIND", _ => CombatStatMods.None, Ps);
        double withRes = ZoneCombat.AcisElementalLandSqrtMultiplier(caster, target, "WIND", _ => windRes, Ps);
        Assert.True(withRes < noRes, $"NPC wind res via StatMods should lower mul: {noRes} -> {withRes}");
    }

    [Fact]
    public void Perfect_shield_blocks_debuff_land()
    {
        var (world, caster, target) = Bench();
        var skill = SimpleDebuffSkill();
        Assert.True(skill.TryLevelData(1, out var lv));
        Assert.False(world.TestRollDebuffLand(caster, target, skill, lv, out var chance,
            shieldDefenseOverride: ZoneCombat.AcisShieldPerfect));
        Assert.Equal(0, chance);
    }

    [Fact]
    public void Skill_roll_plus_one_effect_template_uses_exactly_two_rolls()
    {
        var (world, caster, target) = Bench();
        var skill = SkillPlusOneEffectRoll();
        Assert.True(skill.TryLevelData(1, out var lv));
        Assert.True(world.TestRollDebuffLand(caster, target, skill, lv, out _, testRng: new ScriptedRandom(5, 5)));
    }

    [Fact]
    public void Simple_debuff_skill_performs_only_one_rng_roll()
    {
        var (world, caster, target) = Bench();
        var skill = SimpleDebuffSkill();
        Assert.True(skill.TryLevelData(1, out var lv));
        world.TestRollDebuffLand(caster, target, skill, lv, out _, testRng: new ThrowOnSecondRng());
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
        var game = GameData.LoadDefault();
        var curse = game.Skills.Find(1163);
        Assert.NotNull(curse);
        Assert.True(curse!.TryLevelData(1, out var lv));
        var (world, caster, target) = Bench(targetNpcType: "RaidBoss");
        Assert.False(world.TestRollDebuffLand(caster, target, curse, lv, out _, raidRollOverride: 2,
            testRng: new ScriptedRandom(0)));
        world.TestRollDebuffLand(caster, target, curse, lv, out var raidChance, raidRollOverride: 1,
            testRng: new ScriptedRandom(0));
        Assert.True(raidChance > 0);
        Assert.True(world.TestRollDebuffLand(caster, target, curse, lv, out _, raidRollOverride: 1,
            testRng: new ScriptedRandom(0)));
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

    [Fact]
    public void Monte_carlo_land_share_matches_golden_4038()
    {
        var game = GameData.LoadDefault();
        var tpl = game.Skills.Find(4038);
        Assert.NotNull(tpl);
        Assert.True(tpl!.TryLevelData(1, out var lv));
        double expected = Goldens.RootElement.GetProperty("cases").EnumerateArray()
            .First(c => c.GetProperty("name").GetString() == "4038_npc_vs_player80_lvl1")
            .GetProperty("expectedChance").GetDouble();
        var rng = new Random(4038);
        int trials = 20_000;
        int lands = 0;
        var (world, _, _) = Bench(targetMDef: 400);
        var caster = new ZoneEntity
        {
            ObjectId = 51,
            Kind = ZoneEntityKind.Npc,
            NpcId = 20002,
            NpcType = "Monster",
            Level = 36,
            MAtk = 120,
            MaxHp = 500,
            CurHp = 500,
            X = 100,
            Y = 100,
            Z = 0,
        };
        var target = new ZoneEntity
        {
            ObjectId = 52,
            Kind = ZoneEntityKind.Npc,
            NpcId = 12077,
            NpcType = "Pet",
            Level = 80,
            MDef = 400,
            MaxHp = 500,
            CurHp = 500,
            X = 110,
            Y = 100,
            Z = 0,
        };
        world.PlaceEntity(caster);
        world.PlaceEntity(target);
        Assert.Equal(25, NpcCatalog.LoadDefault().Get(12077).Men);
        for (int i = 0; i < trials; i++)
            if (world.TestRollDebuffLand(caster, target, tpl, lv, out _, testRng: rng))
                lands++;
        double observed = lands * 100d / trials;
        Assert.True(Math.Abs(observed - expected) < 1.5,
            $"observed {observed:F2}% vs golden {expected:F2}% over {trials} trials");
    }

    [Fact]
    public void Every_debuff_cubic_action_positive_chance_single_roll()
    {
        var cubics = CubicCatalog.LoadDefault();
        var (world, owner, target) = Bench();
        foreach (var action in cubics.Actions.Where(a => a.Debuff))
        {
            Assert.True(action.EffectPower > 0, $"cubic action {action.SkillId} effectPower");
            var skill = world.TestCubicActionSkill(action);
            Assert.True(skill.TryLevelData(1, out var lv));
            Assert.False(string.IsNullOrWhiteSpace(skill.EffectType));
            Assert.True(world.TestRollDebuffLand(owner, target, skill, lv, out _,
                debuffMAtkOverride: 900, testRng: CubicDebuffLandRng(0)));
        }
    }


    [Fact]
    public void Skill_1290_blizzard_validates_in_catalog()
    {
        var game = GameData.LoadDefault();
        var tpl = game.Skills.Find(1290);
        Assert.NotNull(tpl);
        Assert.Null(DebuffLandMetadata.ValidateLandRateFields(tpl!));
        Assert.Equal("WATER", tpl!.Element);
        Assert.True(tpl.TryLevelData(1, out var lv));
        var goldenCase = Goldens.RootElement.GetProperty("cases").EnumerateArray()
            .First(c => c.GetProperty("name").GetString() == "1290_blizzard_per_effect");
        double golden = goldenCase.GetProperty("expectedChance").GetDouble();
        var inputs = goldenCase.GetProperty("inputs");
        var bonuses = GameData.LoadDefault().Classes!.StatBonuses;
        var req = new ZoneCombat.AcisDebuffLandRequest(
            inputs.GetProperty("baseChance").GetDouble(),
            inputs.GetProperty("effectType").GetString(),
            inputs.GetProperty("isMagic").GetBoolean(),
            inputs.GetProperty("attackerLevel").GetInt32(),
            inputs.GetProperty("targetLevel").GetInt32(),
            inputs.GetProperty("magicLevel").GetInt32(),
            inputs.GetProperty("levelDepend").GetInt32(),
            inputs.GetProperty("targetCon").GetInt32(),
            inputs.GetProperty("targetMen").GetInt32(),
            inputs.GetProperty("mAtk").GetDouble(),
            inputs.GetProperty("mDef").GetDouble(),
            inputs.GetProperty("bss").GetBoolean(),
            false,
            inputs.GetProperty("vulnMultiplier").GetDouble(),
            (byte)inputs.GetProperty("shieldDefense").GetInt32(),
            false,
            -1,
            bonuses);
        Assert.Equal(golden, ZoneCombat.CalcEffectSuccessChancePercent(in req), 1);

    }

    internal sealed class CountingRng(int firstRoll = 0) : Random
    {
        public int LandRollCount { get; private set; }
        public override int Next(int maxExclusive)
        {
            LandRollCount++;
            return Math.Clamp(firstRoll, 0, Math.Max(1, maxExclusive) - 1);
        }
    }

    [Fact]
    public void Skill_1290_blizzard_uses_skill_roll_plus_one_effect_roll()
    {
        var game = GameData.LoadDefault();
        var tpl = game.Skills.Find(1290);
        Assert.NotNull(tpl);
        Assert.True(tpl!.TryLevelData(1, out var lv));
        var (world, caster, target) = Bench(targetMDef: 350);
        caster.MAtk = 600;
        caster.Level = 80;
        var rng = new CountingRng();
        world.TestRollDebuffLand(caster, target, tpl, lv, out _, testRng: rng);
        Assert.Equal(2, rng.LandRollCount);
    }

    [Fact]
    public void Monte_carlo_land_share_matches_golden_1206()
    {
        var game = GameData.LoadDefault();
        var tpl = game.Skills.Find(1206);
        Assert.NotNull(tpl);
        Assert.True(tpl!.TryLevelData(1, out var lv));
        double expected = Goldens.RootElement.GetProperty("cases").EnumerateArray()
            .First(c => c.GetProperty("name").GetString() == "1206_low_ml_vs80_levelDepend2")
            .GetProperty("expectedChance").GetDouble();
        var rng = new Random(1206);
        int trials = 20_000;
        int lands = 0;
        var (world, _, _) = Bench(targetMDef: 400);
        var caster = new ZoneEntity
        {
            ObjectId = 54,
            Kind = ZoneEntityKind.Npc,
            NpcId = 20002,
            NpcType = "Monster",
            Level = 36,
            MAtk = 90,
            MaxHp = 500,
            CurHp = 500,
            X = 100,
            Y = 100,
            Z = 0,
        };
        world.PlaceEntity(caster);
        var target = new ZoneEntity
        {
            ObjectId = 53,
            Kind = ZoneEntityKind.Npc,
            NpcId = 12077,
            NpcType = "Pet",
            Level = 80,
            MDef = 400,
            MaxHp = 500,
            CurHp = 500,
            X = 110,
            Y = 100,
            Z = 0,
        };
        world.PlaceEntity(target);
        world.TestRollDebuffLand(caster, target, tpl, lv, out var singleChance, testRng: new ScriptedRandom(0));
        double golden = Goldens.RootElement.GetProperty("cases").EnumerateArray()
            .First(c => c.GetProperty("name").GetString() == "1206_low_ml_vs80_levelDepend2")
            .GetProperty("expectedChance").GetDouble();
        Assert.True(Math.Abs(singleChance - golden) < 0.5,
            $"single-roll chance {singleChance:F2}% vs golden {golden:F2}%");
        for (int i = 0; i < trials; i++)
            if (world.TestRollDebuffLand(caster, target, tpl, lv, out _, testRng: rng))
                lands++;
        double observed = lands * 100d / trials;
        Assert.True(Math.Abs(observed - expected) < 1.5,
            $"observed {observed:F2}% vs golden {expected:F2}% over {trials} trials");
    }

    [Fact]
    public void Area_debuff_perfect_shield_blocks_land_roll()
    {
        var game = GameData.LoadDefault();
        var tpl = game.Skills.Find(1208);
        Assert.NotNull(tpl);
        Assert.Equal("AURA", tpl!.TargetType);
        Assert.True(tpl.TryLevelData(1, out var lv));
        var (world, caster, target) = Bench();
        Assert.False(world.TestRollDebuffLand(caster, target, tpl, lv, out var chance,
            shieldDefenseOverride: ZoneCombat.AcisShieldPerfect));
        Assert.Equal(0, chance);
    }

    /// <summary>Legitimate 1% floors documented in PR #1530 (ignoreResists or pinned clamp_min_1 style).</summary>
    public static IReadOnlyList<int> LegitimateOnePercentLandExceptions { get; } =
    [
        // NPC skills evaluated at rank 1 vs lv80 bench target: (magicLevel + levelDepend) << target level
        // drives AcisLevelModifier negative enough that composed rate clamps to 1%.
        4118, 4259, 4657, 4658,
    ];

    [Fact]
    public void Rolling_debuffs_not_silent_one_percent_without_reason()
    {
        var game = GameData.LoadDefault();
        var (world, caster, target) = Bench();
        target.Level = 80;
        var suspect = new List<string>();
        foreach (var tpl in game.Skills.Skills.Where(s => s.IsDebuff))
        {
            if (DebuffLandMetadata.ValidateLandRateFields(tpl) != null)
                continue;
            if (AcisDebuffLandPath.IsGuaranteed(tpl) || AcisDebuffLandCatalog.ServerForceApply(tpl.SkillId))
                continue;
            if (!tpl.TryLevelData(1, out var lv))
                continue;
            world.TestRollDebuffLand(caster, target, tpl, lv, out var chance, testRng: new Random(tpl.SkillId));
            if (chance > ZoneCombat.AcisMinLandRate + 0.05)
                continue;
            if (tpl.IgnoreResists || tpl.EffectPowerAt(1) <= 1)
                continue;
            if (LegitimateOnePercentLandExceptions.Contains(tpl.SkillId))
                continue;
            suspect.Add($"{tpl.SkillId} {tpl.Name} chance={chance:F2}");
        }
        Assert.True(suspect.Count == 0,
            "debuffs at 1% without documented exception: " + string.Join("; ", suspect.Take(20)));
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