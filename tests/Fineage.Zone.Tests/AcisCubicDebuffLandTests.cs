using Fineage.Game.Services;
using Fineage.Zone.Combat;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class AcisCubicDebuffLandTests
{
    static readonly CubicCatalog Cubics = CubicCatalog.LoadDefault();

    [Fact]
    public void Harmful_cubic_abnormal_actions_require_debuff_flag()
    {
        var offenders = Cubics.Actions
            .Where(CubicCatalog.HarmfulCubicAbnormal)
            .Where(a => !a.Debuff)
            .Select(a => $"{a.SkillId} kind={a.Kind}")
            .ToList();
        Assert.True(offenders.Count == 0, string.Join("; ", offenders));
    }

    [Theory]
    [InlineData(2)]
    public void Debuff_cubics_never_land_on_raid_when_raid_roll_blocks(int raidRoll)
    {
        Assert.NotEqual(1, raidRoll);
        var (world, owner, _) = AcisDebuffLandRollTests.Bench();
        var raid = new ZoneEntity
        {
            ObjectId = 90,
            Kind = ZoneEntityKind.Npc,
            NpcId = 25001,
            NpcType = "RaidBoss",
            Level = 80,
            MDef = 400,
            MaxHp = 500_000,
            CurHp = 500_000,
            X = 110,
            Y = 100,
            Z = 0,
        };
        world.PlaceEntity(raid);
        const double cubicMAtk = 1200;
        foreach (var action in Cubics.Actions.Where(a => a.Debuff))
        {
            var skill = world.TestCubicActionSkill(action);
            Assert.True(skill.TryLevelData(1, out var lv));
            Assert.False(world.TestRollDebuffLand(owner, raid, skill, lv, out _,
                debuffMAtkOverride: cubicMAtk, raidRollOverride: raidRoll,
                testRng: AcisDebuffLandRollTests.CubicDebuffLandRng(0)));
        }
    }

    [Fact]
    public void Debuff_cubic_raid_roll_one_can_land_with_favorable_roll()
    {
        var action = Cubics.Action(4053)!;
        var (world, owner, _) = AcisDebuffLandRollTests.Bench();
        var raid = new ZoneEntity
        {
            ObjectId = 91,
            Kind = ZoneEntityKind.Npc,
            NpcId = 25001,
            NpcType = "RaidBoss",
            Level = 80,
            MDef = 100,
            MaxHp = 500_000,
            CurHp = 500_000,
            X = 110,
            Y = 100,
            Z = 0,
        };
        world.PlaceEntity(raid);
        var skill = world.TestCubicActionSkill(action);
        Assert.True(skill.TryLevelData(1, out var lv));
        world.TestRollDebuffLand(owner, raid, skill, lv, out var chance,
            debuffMAtkOverride: 2000, raidRollOverride: 1, testRng: AcisDebuffLandRollTests.CubicDebuffLandRng(0));
        Assert.True(chance > ZoneCombat.AcisMinLandRate);
        Assert.True(world.TestRollDebuffLand(owner, raid, skill, lv, out _,
            debuffMAtkOverride: 2000, raidRollOverride: 1, testRng: AcisDebuffLandRollTests.CubicDebuffLandRng(0)));
    }

    [Fact]
    public void Debuff_cubic_land_meta_matches_pinned_acis_xml()
    {
        foreach (var action in Cubics.Actions.Where(a => a.Debuff))
        {
            Assert.True(action.EffectPower > 0, $"{action.SkillId} effectPower");
            Assert.False(string.IsNullOrWhiteSpace(action.EffectType), $"{action.SkillId} effectType");
            var (world, _, _) = AcisDebuffLandRollTests.Bench();
            var skill = world.TestCubicActionSkill(action);
            Assert.Equal(action.EffectPower, skill.EffectPowerAt(1));
            Assert.Equal(action.EffectType, skill.EffectType);
            Assert.Equal(action.LevelDepend, skill.LevelDepend.GetValueOrDefault());
        }
    }

    [Fact]
    public void Cubic_matk_uses_summon_power_not_owner_matk()
    {
        var action = Cubics.Action(4053)!;
        var (world, weak, target) = AcisDebuffLandRollTests.Bench();
        weak.MAtk = 50;
        var strong = new ZoneEntity
        {
            ObjectId = 71,
            Kind = ZoneEntityKind.Player,
            Level = weak.Level,
            MAtk = 900,
            Session = weak.Session,
            X = weak.X,
            Y = weak.Y,
            Z = weak.Z,
        };
        world.PlaceEntity(strong);
        var skill = world.TestCubicActionSkill(action);
        Assert.True(skill.TryLevelData(1, out var lv));
        const double cubicPower = 1141;
        world.TestRollDebuffLand(weak, target, skill, lv, out var weakChance, debuffMAtkOverride: cubicPower,
            testRng: AcisDebuffLandRollTests.CubicDebuffLandRng(50));
        world.TestRollDebuffLand(strong, target, skill, lv, out var strongChance, debuffMAtkOverride: cubicPower,
            testRng: AcisDebuffLandRollTests.CubicDebuffLandRng(50));
        Assert.Equal(weakChance, strongChance, 3);
    }

    [Fact]
    public void Every_debuff_cubic_action_rolls_reflect_then_land()
    {
        var (world, owner, target) = AcisDebuffLandRollTests.Bench();
        foreach (var action in Cubics.Actions.Where(a => a.Debuff))
        {
            var skill = world.TestCubicActionSkill(action);
            Assert.True(skill.TryLevelData(1, out var lv));
            var rng = new AcisDebuffLandRollTests.CountingRng(0);
            world.TestRollDebuffLand(owner, target, skill, lv, out _, debuffMAtkOverride: 800, testRng: rng);
            Assert.Equal(2, rng.LandRollCount);
        }
    }
}