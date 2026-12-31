using Fineage.Accounts;
using Fineage.Game;
using Fineage.Zone.Combat;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis calcSkillSuccess / calcEffectSuccess + jewellery defenceTraits.</summary>
public sealed class DebuffLandRateTests
{
    const int RingOfQueenAnt = 6660;
    static readonly StatBonusTable Bonuses = GameData.LoadDefault().Classes!.StatBonuses;

    [Fact]
    public void Vuln_multiplier_scales_land_chance()
    {
        double bare = Land(80, 1d);
        double resisted = Land(80, 0.7);
        Assert.True(bare > resisted, $"bare {bare} should exceed resisted {resisted}");
        Assert.True(resisted >= ZoneCombat.AcisMinLandRate);
    }

    [Fact]
    public void Debuff_land_chance_scales_with_target_MEN_via_stat_modifier()
    {
        double lowMen = Land(80, 1d, men: 20);
        double highMen = Land(80, 1d, men: 40);
        Assert.True(lowMen > highMen, $"lower MEN should land more often: {lowMen} vs {highMen}");
    }

    [Fact]
    public void Debuff_land_chance_scales_with_level_depend()
    {
        double tight = Land(80, 1d, magicLvl: 14, lvlDep: 2, tgtLvl: 80);
        double loose = Land(80, 1d, magicLvl: 70, lvlDep: 0, tgtLvl: 80);
        Assert.True(loose > tight, $"loose {loose} vs tight {tight}");
    }

    [Fact]
    public void Queen_ant_ring_feeds_poison_hold_into_player_defence_traits()
    {
        var game = GameData.LoadDefault();
        var bag = new PlayerInventory(game.Items);
        var player = new ZoneEntity
        {
            ObjectId = 1,
            Kind = ZoneEntityKind.Player,
            ClassId = 0,
            Level = 80,
            Inventory = bag
        };
        var world = TestZoneWorld.Own(new ZoneWorld(loadTestCombat: LoadTestCombatSettings.Disabled, expertisePenalty: true, trainerSpLearn: true, game: game, adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        Assert.Null(world.PlayerDefenceTraits(player));

        bag.Equip(bag.Add(RingOfQueenAnt));
        world.RefreshGearSkills(player);
        // aCis 3562: poison resist is poisonVuln addMul, not DefenceTrait poison (see NetJewelryEquipSkillTests).
        Assert.Equal(40d, world.PlayerStatMods(player).Apply(CombatStat.PoisonVuln, 100d), 0);
        var traits = world.PlayerDefenceTraits(player);
        Assert.NotNull(traits);
        Assert.False(traits!.ContainsKey("poison"));
        Assert.Equal(1.20, traits["hold"], 3);
    }

    static double Land(
        double baseChance,
        double vuln,
        int men = 40,
        int magicLvl = 70,
        int lvlDep = 1,
        int tgtLvl = 80) =>
        ZoneCombat.CalcEffectSuccessChancePercent(new ZoneCombat.AcisDebuffLandRequest(
            baseChance, "DEBUFF", true, 80, tgtLvl, magicLvl, lvlDep, 43, men, 200, 200,
            false, false, vuln, 0, false, -1, Bonuses));
}