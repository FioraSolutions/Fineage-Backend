using Fineage.Game;
using Fineage.Zone.Combat;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class ZoneNpcRaceGainHpFormulaTests
{
    static (ZoneWorld World, ZoneEntity Player) MinimalPlayer()
    {
        var game = GameData.LoadDefault();
        var player = new ZoneEntity
        {
            ObjectId = 1,
            Kind = ZoneEntityKind.Player,
            ClassId = 0,
            Level = 1,
            Inventory = new PlayerInventory(game.Items),
            MaxHp = 500,
            CurHp = 500,
            MaxMp = 200,
            CurMp = 200,
        };
        var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        world.PlaceEntity(player);
        return (world, player);
    }
    [Theory]
    [InlineData(40, 0, 1.4)]
    [InlineData(40, 85, 0.55)]
    public void Npc_race_phys_multiplier_matches_acis_formula(double pAtkBonus, double pDefValue, double expected)
    {
        var atk = new NpcRaceStatMods();
        atk.Add(new NpcRaceStatFunc(true, NpcRaceDamageCategory.Insects, 'a', [pAtkBonus]), 1);
        var def = new NpcRaceStatMods();
        def.Add(new NpcRaceStatFunc(false, NpcRaceDamageCategory.Insects, 'm', [pDefValue / 100d]), 1);
        double mult = NpcRaceStatCatalog.PhysDamageMultiplier(true, "BUG", atk, def);
        Assert.Equal(expected, mult, 3);
    }

    [Fact]
    public void Npc_race_multiplier_neutral_when_no_race_funcs()
    {
        Assert.Equal(1d, NpcRaceStatCatalog.PhysDamageMultiplier(true, "BUG", NpcRaceStatMods.None, NpcRaceStatMods.None));
    }

    [Fact]
    public void Npc_race_multiplier_skipped_for_player_target()
    {
        var atk = new NpcRaceStatMods();
        atk.Add(new NpcRaceStatFunc(true, NpcRaceDamageCategory.Insects, 'a', [40]), 1);
        Assert.Equal(1d, NpcRaceStatCatalog.PhysDamageMultiplier(false, "BUG", atk, null));
    }

    [Fact]
    public void HealEffect_mul_on_healed_target_matches_gainHp_semantics()
    {
        var (world, player) = MinimalPlayer();
        player.TestCombatFuncs = [new SkillStatFunc(CombatStat.HealEffect, 'm', [1.04])];
        Assert.Equal(104, world.HealedAmount(player, 100));
    }
}