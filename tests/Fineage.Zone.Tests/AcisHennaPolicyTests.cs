using Fineage.Accounts;
using Fineage.Game;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>FIN-1011 PR 3: zone henna wear/remove round-trip with aCis C6 slot and duplicate guards.</summary>
public sealed class AcisHennaPolicyTests
{
    const int Adena = 57;
    const int Dye1Item = 4445;
    static int _acctSeq;
    static string FreshAccount() => $"h{Interlocked.Increment(ref _acctSeq):D5}";

    [Fact]
    public async Task First_class_before_level_20_cannot_wear_symbols()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var player = await bench.EnterAsync(
            FreshAccount(),
            "Under20",
            [new StoredItem(Adena, 100_000, -1), new StoredItem(Dye1Item, 20, -1)],
            classId: 1,
            level: 19);
        Assert.Equal(ZoneWorld.HennaWearResult.NoSlotEntitlement,
            bench.World.TryWearHennaPaying(player.Player, 1, out _, out _, out _));
    }

    [Fact]
    public async Task Base_class_cannot_wear_even_at_level_20()
    {
        var henna = HennaCatalog.Parse("""
            {"hennas":[{"dyeId":900,"name":"universal","itemId":4445,"level":1,"str":1,"con":0,"dex":0,"int":0,"men":0,"wit":0,
            "wearCount":10,"wearFee":1000,"cancelCount":5,"cancelFee":200,"classIds":[]}]}
            """);
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, henna: henna);
        var player = await bench.EnterAsync(
            FreshAccount(),
            "BaseFighter",
            [new StoredItem(Adena, 100_000, -1), new StoredItem(Dye1Item, 20, -1)],
            classId: HumanClasses.Fighter,
            level: 20);
        Assert.Equal(ZoneWorld.HennaWearResult.NoSlotEntitlement,
            bench.World.TryWearHennaPaying(player.Player, 900, out _, out _, out _));
    }

    [Fact]
    public async Task First_class_gets_two_slots_third_symbol_rejected()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var player = await bench.EnterAsync(
            FreshAccount(),
            "WarriorSlots",
            [new StoredItem(Adena, 500_000, -1), new StoredItem(Dye1Item, 50, -1), new StoredItem(4446, 50, -1), new StoredItem(4447, 50, -1)],
            classId: 1,
            level: 25);

        Assert.Equal(ZoneWorld.HennaWearResult.Ok,
            bench.World.TryWearHennaPaying(player.Player, 1, out int s0, out _, out _));
        Assert.Equal(ZoneWorld.HennaWearResult.Ok,
            bench.World.TryWearHennaPaying(player.Player, 2, out int s1, out _, out _));
        Assert.Equal(0, s0);
        Assert.Equal(1, s1);
        Assert.Equal(ZoneWorld.HennaWearResult.NoFreeSlot,
            bench.World.TryWearHennaPaying(player.Player, 3, out _, out _, out _));
    }

    [Fact]
    public async Task Duplicate_symbol_refused_without_consuming_dye()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var player = await bench.EnterAsync(
            FreshAccount(),
            "DupGuard",
            [new StoredItem(Adena, 200_000, -1), new StoredItem(Dye1Item, 50, -1)],
            classId: 1,
            level: 25);
        int before = player.Inventory.CountOf(Dye1Item);

        Assert.Equal(ZoneWorld.HennaWearResult.Ok,
            bench.World.TryWearHennaPaying(player.Player, 1, out _, out _, out _));
        Assert.Equal(ZoneWorld.HennaWearResult.DuplicateSymbol,
            bench.World.TryWearHennaPaying(player.Player, 1, out _, out _, out _));
        Assert.Equal(before - 10, player.Inventory.CountOf(Dye1Item));
    }

    [Fact]
    public async Task Third_slot_unlocks_for_second_class_at_level_40()
    {
        const int dye2Item = 4481;
        const int dye3Item = 4482;
        const int dye4Item = 4483;
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var player = await bench.EnterAsync(
            FreshAccount(),
            "Glad40",
            [
                new StoredItem(Adena, 1_000_000, -1),
                new StoredItem(dye2Item, 50, -1),
                new StoredItem(dye3Item, 50, -1),
                new StoredItem(dye4Item, 50, -1)
            ],
            classId: 2,
            level: 40);

        Assert.Equal(ZoneWorld.HennaWearResult.Ok, bench.World.TryWearHennaPaying(player.Player, 37, out _, out _, out _));
        Assert.Equal(ZoneWorld.HennaWearResult.Ok, bench.World.TryWearHennaPaying(player.Player, 38, out _, out _, out _));
        Assert.Equal(ZoneWorld.HennaWearResult.Ok, bench.World.TryWearHennaPaying(player.Player, 39, out int third, out _, out _));
        Assert.Equal(2, third);
    }

    [Fact]
    public async Task Wear_and_cancel_restore_inventory_and_clear_stats()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var player = await bench.EnterAsync(
            FreshAccount(),
            "RoundTrip",
            [new StoredItem(Adena, 100_000, -1), new StoredItem(Dye1Item, 20, -1)],
            classId: 1,
            level: 20);
        int dye0 = player.Inventory.CountOf(Dye1Item);

        Assert.Equal(ZoneWorld.HennaWearResult.Ok,
            bench.World.TryWearHennaPaying(player.Player, 1, out int slot, out _, out _));
        Assert.Equal(1, player.Player.HennaStr);
        Assert.Equal(-3, player.Player.HennaCon);

        Assert.Equal(ZoneWorld.HennaCancelResult.Ok, bench.World.TryCancelHennaPaying(player.Player, slot));
        Assert.Equal(0, player.Player.HennaDye1);
        Assert.Equal(0, player.Player.HennaStr);
        Assert.Equal(0, player.Player.HennaCon);
        Assert.Equal(dye0 - 10 + 5, player.Inventory.CountOf(Dye1Item));
    }
}