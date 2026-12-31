using Fineage.Accounts;
using Fineage.Game;
using Fineage.Protocol;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Mobius jewelry item_skill (Ring of Queen Ant 6660 → skill 3562): GearSkills + SkillList fanout + combat mods.
/// </summary>
[Trait("Category", "Integration")]
public sealed class NetJewelryEquipSkillTests
{
    const int RingOfQueenAnt = 6660;
    const int RingSkill = 3562;

    static StoredItem Bag(int itemId) => new(itemId, 1, -1);

    static SkillListMsg LastSkillList(NetBridgeRecorder rec) =>
        Assert.IsType<SkillListMsg>(rec.Of(nameof(IWorldEventPublisher.FanoutSkillList)).Last()[1]);

    [Fact]
    public void Ring_of_queen_ant_raises_accuracy_and_crit_dmg()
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
        int accWithout = world.PlayerStats(player).Accuracy;
        double critWithout = world.PlayerStats(player).CritDmg;

        int mpWithout = player.MaxMp;
        // Seed class maxima then fold jewelry maxMp via RefreshPlayerMaxima.
        world.RefreshPlayerMaxima(player, fanout: false);
        mpWithout = player.MaxMp;

        bag.Equip(bag.Add(RingOfQueenAnt));
        world.RefreshGearSkills(player);
        var with = world.PlayerStats(player);
        world.RefreshPlayerMaxima(player, fanout: false);
        Assert.Contains(RingSkill, player.GearSkills.Keys);
        Assert.True(with.Accuracy > accWithout, $"acc {with.Accuracy} should exceed bare {accWithout}");
        Assert.True(with.CritDmg > critWithout, $"critDmg {with.CritDmg} should exceed bare {critWithout}");
        Assert.Equal(mpWithout + 21, player.MaxMp);
        // aCis 3562 (3500-3599.xml): poisonVuln/rootVuln addMul — no DefenceTrait POISON row; sync strips overlapping Mobius trait.
        Assert.Equal(
            40d,
            world.PlayerStatMods(player).Apply(CombatStat.PoisonVuln, 100d),
            0);
        var traits = world.PlayerDefenceTraits(player);
        Assert.NotNull(traits);
        Assert.False(traits!.ContainsKey("poison"), "poison resist is poisonVuln addMul on aCis, not DefenceTrait");
        Assert.True(traits.ContainsKey("hold"), "Mobius defenceTraits.hold kept where aCis has no overlapping vuln stat");

        // both_fingers fills LFinger first
        bag.Unequip(bag.GetEquipped(PaperdollSlot.LFinger)!);
        world.RefreshGearSkills(player);
        world.RefreshPlayerMaxima(player, fanout: false);
        Assert.Equal(accWithout, world.PlayerStats(player).Accuracy);
        Assert.Equal(critWithout, world.PlayerStats(player).CritDmg);
        Assert.DoesNotContain(RingSkill, player.GearSkills.Keys);
        Assert.Equal(mpWithout, player.MaxMp);
    }

    [Fact]
    public async Task Equipping_ring_of_queen_ant_fans_out_SkillList_with_passive()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        BenchPlayer actor = await bench.EnterAsync(
            "qaring",
            "Alden",
            [Bag(RingOfQueenAnt)],
            level: 80);
        bench.Rec.Calls.Clear();

        Assert.Null(await actor.Use(actor.Slot(RingOfQueenAnt)));
        Assert.NotEmpty(bench.Rec.Of(nameof(IWorldEventPublisher.FanoutSkillList)));
        var list = LastSkillList(bench.Rec);
        Assert.Contains(list.Skills, s => s.SkillId == RingSkill && s.Level == 1);

        bench.Rec.Calls.Clear();
        // both_fingers places into LFinger first
        Assert.Null(await actor.Unequip((int)PaperdollSlot.LFinger));
        Assert.NotEmpty(bench.Rec.Of(nameof(IWorldEventPublisher.FanoutSkillList)));
        var after = LastSkillList(bench.Rec);
        Assert.DoesNotContain(after.Skills, s => s.SkillId == RingSkill);
    }
}
