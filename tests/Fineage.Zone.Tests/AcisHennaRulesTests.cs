using Fineage.Accounts;
using Fineage.Game;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>FIN-1011 PR 3: aCis C6 henna equip gates and paid round-trip.</summary>
public sealed class AcisHennaRulesTests
{
    const int Adena = 57;
    const int Dye1Item = 4445;

    [Fact]
    public void Base_class_cannot_wear_henna()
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
            ClassId = HumanClasses.Fighter,
            Level = 25,
            Inventory = new PlayerInventory(GameData.LoadDefault().Items)
        };
        Assert.False(world.TryWearHenna(player, 1, out _));
        Assert.Equal(ZoneWorld.HennaWearResult.NotEligible,
            world.TryWearHennaPaying(player, 1, out _, out _, out _));
    }

    [Fact]
    public void First_class_is_limited_to_two_active_slots()
    {
        var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        var player = new ZoneEntity
        {
            ObjectId = 2,
            Kind = ZoneEntityKind.Player,
            ClassId = 1,
            Level = 25,
            Inventory = new PlayerInventory(GameData.LoadDefault().Items)
        };
        Assert.True(world.TryWearHenna(player, 1, out int s0));
        Assert.True(world.TryWearHenna(player, 2, out int s1));
        Assert.Equal(0, s0);
        Assert.Equal(1, s1);
        Assert.False(world.TryWearHenna(player, 3, out _));
        Assert.Equal(ZoneWorld.HennaWearResult.NoFreeSlot,
            world.TryWearHennaPaying(player, 3, out _, out _, out _));
        Assert.Equal(0, player.HennaDye3);
    }

    [Fact]
    public void Second_class_unlocks_third_slot_and_still_caps_str_bonus()
    {
        var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        var player = new ZoneEntity
        {
            ObjectId = 3,
            Kind = ZoneEntityKind.Player,
            ClassId = 2,
            Level = 40,
            Inventory = new PlayerInventory(GameData.LoadDefault().Items)
        };
        Assert.True(world.TryWearHenna(player, 37, out _));
        Assert.True(world.TryWearHenna(player, 38, out _));
        Assert.True(world.TryWearHenna(player, 39, out int third));
        Assert.Equal(2, third);
        world.SetHennaSlot(player, 0, 121);
        world.SetHennaSlot(player, 1, 122);
        Assert.Equal(5, player.HennaStr);
    }

    [Fact]
    public void Duplicate_symbol_is_rejected_before_consume()
    {
        var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        var player = new ZoneEntity
        {
            ObjectId = 4,
            Kind = ZoneEntityKind.Player,
            ClassId = 1,
            Level = 25,
            Inventory = new PlayerInventory(GameData.LoadDefault().Items)
        };
        player.Inventory!.Add(Dye1Item, 30);
        player.Inventory.Add(Adena, 100_000);
        int before = player.Inventory.CountOf(Dye1Item);
        Assert.True(world.TryWearHenna(player, 1, out _));
        Assert.Equal(ZoneWorld.HennaWearResult.DuplicateSymbol,
            world.TryWearHennaPaying(player, 1, out _, out _, out _));
        Assert.Equal(before, player.Inventory.CountOf(Dye1Item));
    }

    [Fact]
    public async Task Equip_remove_round_trip_restores_dye_and_stats()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var player = await bench.EnterAsync(
            "hennaacis3",
            "Tattoo",
            [new StoredItem(Adena, 100_000, -1), new StoredItem(Dye1Item, 20, -1)],
            classId: 1,
            level: 28);
        int dyeBefore = player.Inventory.CountOf(Dye1Item);
        int adenaBefore = player.Inventory.CountOf(Adena);
        Assert.Equal(ZoneWorld.HennaWearResult.Ok,
            bench.World.TryWearHennaPaying(player.Player, 1, out int slot, out _, out _));
        Assert.Equal(1, player.Player.HennaStr);
        Assert.Equal(-3, player.Player.HennaCon);
        Assert.Equal(ZoneWorld.HennaCancelResult.Ok, bench.World.TryCancelHennaPaying(player.Player, slot));
        Assert.Equal(0, player.Player.HennaDye1);
        Assert.Equal(0, player.Player.HennaStr);
        var dye = HennaCatalog.LoadDefault().TryGet(1, out var def) ? def : null;
        Assert.NotNull(dye);
        Assert.Equal(dyeBefore - dye.WearCount + dye.CancelCount, player.Inventory.CountOf(Dye1Item));
        Assert.Equal(adenaBefore - dye.WearFee - dye.CancelFee, player.Inventory.CountOf(Adena));
    }
}