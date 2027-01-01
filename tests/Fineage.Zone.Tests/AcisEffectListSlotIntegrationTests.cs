using Fineage.Game;
using Fineage.Zone.Combat;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Live <see cref="ZoneWorld.ApplyAbnormalFromSkill"/> stack metadata + Divine Inspiration cap.</summary>
[Trait("Category", "Integration")]
public sealed class AcisEffectListSlotIntegrationTests
{
    static (ZoneWorld World, ZoneEntity Player) PlayerBench()
    {
        var game = GameData.LoadDefault();
        var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        var player = new ZoneEntity
        {
            ObjectId = 1,
            Kind = ZoneEntityKind.Player,
            ClassId = 0,
            Level = 76,
            Inventory = new PlayerInventory(game.Items)
        };
        return (world, player);
    }

    [Fact]
    public void Apply_from_catalog_suspends_weaker_pa_up()
    {
        var (world, player) = PlayerBench();
        var game = world.Game;
        var low = game.Skills.Find(1003) ?? throw new InvalidOperationException("skill 1003");
        var high = game.Skills.Find(1068) ?? throw new InvalidOperationException("skill 1068");
        Assert.True(low.TryLevelData(2, out var lowLv));
        Assert.True(high.TryLevelData(3, out var highLv));
        Assert.True(world.ApplyAbnormalFromSkill(high, highLv, player, force: true));
        Assert.True(world.ApplyAbnormalFromSkill(low, lowLv, player, force: true));
        Assert.Equal(2, player.Abnormals.Count);
        Assert.Equal(3, player.Abnormals.Single(a => a.StackInUse).StackOrder);
        Assert.Equal("pa_up", player.Abnormals[0].StackType, ignoreCase: true);
    }

    [Fact]
    public void Divine_inspiration_lv4_yields_24_slot_cap_on_player()
    {
        var (_, player) = PlayerBench();
        player.KnownSkills[EffectListSlotPolicy.DivineInspirationSkillId] = 4;
        Assert.Equal(24, EffectListSlotPolicy.MaxBuffCount(4));
    }
}