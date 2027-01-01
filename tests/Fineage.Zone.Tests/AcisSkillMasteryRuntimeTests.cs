using Fineage.Game;
using Fineage.Game.Skills;
using Fineage.Zone.Combat;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis <c>Formulas.calcSkillMastery</c> + reuse / abnormal duration (#1624 PR B).</summary>
public sealed class AcisSkillMasteryRuntimeTests
{
    static (ZoneWorld World, ZoneEntity Player) Fighter(int classId = 0, int level = 77)
    {
        var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        var player = new ZoneEntity
        {
            ObjectId = 1,
            Kind = ZoneEntityKind.Player,
            ClassId = classId,
            Level = level,
            Inventory = new PlayerInventory(GameData.LoadDefault().Items)
        };
        return (world, player);
    }

    [Fact]
    public void Skill_mastery_chance_uses_live_str_bonus_on_fighters()
    {
        var game = GameData.LoadDefault();
        var fighterSkill = game.Skills.Find(3)!;
        var classes = game.Classes!;
        Assert.True(classes.TryGet(0, out var fighter) && fighter != null);
        var attrs = PlayerEffectiveAttributes.From(
            fighter,
            new HennaStatBonus(0, 0, 0, 0, 0, 0),
            classes.StatBonuses);
        var always = new ScriptedRandom(0);
        Assert.False(ZoneCombat.RollSkillMastery(always, 0, false, attrs.StrBonus, attrs.IntBonus, fighterSkill));
        Assert.True(ZoneCombat.RollSkillMastery(
            always, 2, false, attrs.StrBonus, attrs.IntBonus, fighterSkill));
        double intChance = 2 * attrs.IntBonus;
        if (intChance < 100)
        {
            var miss = new ScriptedRandom(99);
            Assert.False(ZoneCombat.RollSkillMastery(
                miss, 2, true, attrs.StrBonus, attrs.IntBonus, fighterSkill));
        }
    }

    [Fact]
    public void Skill_mastery_chance_uses_live_int_bonus_on_mages()
    {
        var game = GameData.LoadDefault();
        var skill = game.Skills.Find(3)!;
        var classes = game.Classes!;
        Assert.True(classes.TryGet(10, out var mysticTemplate) && mysticTemplate != null);
        var attrs = PlayerEffectiveAttributes.From(
            mysticTemplate,
            new HennaStatBonus(0, 0, 0, 0, 0, 0),
            classes.StatBonuses);
        var always = new ScriptedRandom(0);
        Assert.True(ZoneCombat.RollSkillMastery(
            always, 2, true, attrs.StrBonus, attrs.IntBonus, skill));
        double strChance = 2 * attrs.StrBonus;
        if (strChance < 100)
        {
            var miss = new ScriptedRandom(99);
            Assert.False(ZoneCombat.RollSkillMastery(
                miss, 2, false, attrs.StrBonus, attrs.IntBonus, skill));
        }
    }

    [Fact]
    public void Fishing_skill_type_never_rolls_mastery()
    {
        var game = GameData.LoadDefault();
        var fishing = game.Skills.Find(1312)!;
        Assert.Equal("FISHING", fishing.AcisSkillType, ignoreCase: true);
        var always = new ScriptedRandom(0);
        Assert.False(ZoneCombat.RollSkillMastery(always, 99, false, 2, 2, fishing));
    }

    [Fact]
    public void Passive_330_feeds_folded_skill_mastery_stat()
    {
        var (world, p) = Fighter();
        p.KnownSkills[330] = 1;
        Assert.Equal(2, world.PlayerStats(p).SkillMastery, 3);
    }

    [Fact]
    public void Focus_skill_mastery_toggle_multiplies_skill_mastery_stat()
    {
        var (world, p) = Fighter();
        p.KnownSkills[330] = 1;
        ZoneAbnormals.Apply(p.Abnormals, 334, 1, 1200, 0, 1);
        Assert.Equal(2.8, world.PlayerStats(p).SkillMastery, 3);
    }

    [Fact]
    public void Static_reuse_skills_still_eligible_for_mastery_formula()
    {
        var levels = new[] { new SkillLevelData(1, 0, 0, 0, 1, 0, 0) };
        var potionLike = new SkillDefinition(99_881, "Test", false, "A1", "SELF", 0, 3000, 0, false, levels)
        {
            AcisSkillType = "BUFF",
            StaticReuse = true,
            MagicType = 2
        };
        var always = new ScriptedRandom(0);
        Assert.True(ZoneCombat.RollSkillMastery(always, 2, false, 2.5, 1, potionLike));
    }

    [Fact]
    public void Toggle_skills_use_mastery_formula_when_not_fishing()
    {
        var game = GameData.LoadDefault();
        var toggle = game.Skills.Find(334)!;
        Assert.True(SkillPersistRules.IsToggle(toggle));
        var always = new ScriptedRandom(0);
        Assert.True(ZoneCombat.RollSkillMastery(always, 2.8, false, 2, 1, toggle));
    }

    [Fact]
    public void Reuse_and_duration_paths_use_separate_random_draws_like_acis()
    {
        var game = GameData.LoadDefault();
        var skill = game.Skills.Find(3)!;
        var rng = new AlternatingRandom(0, 50);
        var classes = game.Classes!;
        Assert.True(classes.TryGet(0, out var fighter) && fighter != null);
        var attrs = PlayerEffectiveAttributes.From(
            fighter,
            new HennaStatBonus(0, 0, 0, 0, 0, 0),
            classes.StatBonuses);
        bool reuseHit = ZoneCombat.RollSkillMastery(rng, 2, false, attrs.StrBonus, attrs.IntBonus, skill);
        bool durationHit = ZoneCombat.RollSkillMastery(rng, 2, false, attrs.StrBonus, attrs.IntBonus, skill);
        Assert.True(reuseHit);
        Assert.False(durationHit);
    }

    sealed class ScriptedRandom(int value) : Random
    {
        public override int Next(int maxValue) => value;
    }

    /// <summary>Simulates separate aCis <c>Rnd.get(100)</c> rolls for reuse vs effect duration.</summary>
    sealed class AlternatingRandom : Random
    {
        readonly int[] _values;
        int _i;

        public AlternatingRandom(params int[] values) => _values = values;

        public override int Next(int maxValue) => _values[Math.Min(_i++, _values.Length - 1)];
    }
}