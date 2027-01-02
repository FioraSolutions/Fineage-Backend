using Fineage.Game.Services;
using Fineage.Zone.Spawns;
using Fineage.Zone.Tests.Support;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis <c>FeedableBeasts</c> (#1734 PR6).</summary>
public sealed class FeedableBeastsAiTests
{
    const int Px = NetTestKit.ElfX;
    const int Py = NetTestKit.ElfY;
    const int Pz = NetTestKit.ElfZ;
    const int GoldenSpice = 2188;
    const int CrystalSpice = 2189;
    const int BeastOid = 9_330_001;

    static SpawnCatalog Map(string mapId, params SpawnNpcDefinition[] npcs) =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition> { [mapId] = new(mapId, true, npcs) });

    static SpawnNpcDefinition Beast(int objectId, int npcId) =>
        new(objectId, npcId, "Beast", Px + 40, Py, Pz, 0, true, 10_000, 100f, 50f, 0, 0, "",
            Level: 65, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, Lethalable: true,
            NpcType: "FeedableBeast");

    [Fact]
    public void Catalog_matches_feedable_beasts_json()
    {
        var catalog = FeedableBeastsCatalog.LoadDefault();
        Assert.True(catalog.IsSpiceSkill(GoldenSpice));
        Assert.True(catalog.IsSpiceSkill(CrystalSpice));
        Assert.False(catalog.IsSpiceSkill(27));
    }

    [Fact]
    public async Task Golden_spice_grows_Alpen_Kookaburra_stage0_to_stage1_without_loot()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled,
            Map("beast6", Beast(BeastOid, 21451)), "beast6",
            combatRandom: new AlwaysLandCombatRandom());
        Assert.True(kit.World.TryGetEntityById(BeastOid, out var baby));
        var (_, player) = await kit.EnterAsync(classId: 18, level: 65);
        int dropsBefore = kit.World.GroundItemCount();

        kit.World.ApplyFeedableBeastsOnSkillSeeOnStep(player!, baby!, GoldenSpice, forceGrowthSuccess: true);

        Assert.False(kit.World.TryGetEntityById(BeastOid, out _));
        Assert.Equal(dropsBefore, kit.World.GroundItemCount());
        Assert.True(kit.World.CountNpcByTemplate(21452) +
                    kit.World.CountNpcByTemplate(21453) +
                    kit.World.CountNpcByTemplate(21454) +
                    kit.World.CountNpcByTemplate(21455) == 1);
        var grown = kit.World.FindNpcByTemplate(21452)
            ?? kit.World.FindNpcByTemplate(21453)
            ?? kit.World.FindNpcByTemplate(21454)
            ?? kit.World.FindNpcByTemplate(21455);
        Assert.NotNull(grown);
        Assert.Equal(player!.ObjectId, grown!.AggroTargetId);
    }

    [Fact]
    public async Task Crystal_spice_advances_stage1_to_stage2_mob()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled,
            Map("beast6b", Beast(BeastOid, 21456)), "beast6b",
            combatRandom: new AlwaysLandCombatRandom());
        Assert.True(kit.World.TryGetEntityById(BeastOid, out var stage1));
        var (_, player) = await kit.EnterAsync(classId: 18, level: 65);

        kit.World.ApplyFeedableBeastsOnSkillSeeOnStep(player!, stage1!, CrystalSpice, forceGrowthSuccess: true);

        Assert.False(kit.World.TryGetEntityById(BeastOid, out _));
        Assert.True(kit.World.CountNpcByTemplate(21464) + kit.World.CountNpcByTemplate(21466) == 1);
    }

    [Fact]
    public async Task Stage2_tame_roll_spawns_fighter_Tamed_Kookaburra_linked_to_feeder()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled,
            Map("beast6c", Beast(BeastOid, 21460)), "beast6c",
            combatRandom: new AlwaysLandCombatRandom());
        Assert.True(kit.World.TryGetEntityById(BeastOid, out var stage2));
        var (_, fighter) = await kit.EnterAsync(classId: 18, level: 65);

        kit.World.ApplyFeedableBeastsOnSkillSeeOnStep(
            fighter!, stage2!, GoldenSpice, forceGrowthSuccess: true, tameBranchRoll: 0, madCowRoll: 1);

        Assert.False(kit.World.TryGetEntityById(BeastOid, out _));
        Assert.Equal(1, kit.World.CountNpcByTemplate(16017));
        var tamed = kit.World.FindNpcByTemplate(16017);
        Assert.NotNull(tamed);
        Assert.Equal(fighter!.ObjectId, tamed!.Summon!.OwnerObjectId);
        Assert.Equal(tamed.ObjectId, fighter.TamedBeastObjectId);
        Assert.Equal(0, tamed.AggroTargetId);
    }

    [Fact]
    public async Task Stage2_tame_roll_spawns_mage_Tamed_Kookaburra_for_mystic_feeder()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled,
            Map("beast6d", Beast(BeastOid, 21460)), "beast6d",
            combatRandom: new AlwaysLandCombatRandom());
        Assert.True(kit.World.TryGetEntityById(BeastOid, out var stage2));
        var (_, mage) = await kit.EnterAsync(classId: 10, level: 65);

        kit.World.ApplyFeedableBeastsOnSkillSeeOnStep(
            mage!, stage2!, GoldenSpice, forceGrowthSuccess: true, tameBranchRoll: 0, madCowRoll: 1);

        Assert.Equal(1, kit.World.CountNpcByTemplate(16018));
        var tamed = kit.World.FindNpcByTemplate(16018);
        Assert.NotNull(tamed);
        Assert.Equal(mage!.ObjectId, tamed!.Summon!.OwnerObjectId);
    }
}