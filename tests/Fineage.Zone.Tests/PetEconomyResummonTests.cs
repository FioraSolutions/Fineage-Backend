using Fineage.Accounts;
using Fineage.Net.Contract;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>#1574: unsummon + immediate resummon reads the pending pet bag snapshot before economy lands.</summary>
[Trait("Category", "Integration")]
public sealed class PetEconomyResummonTests
{
    const int WolfCollar = 2375, WolfFood = 2515;
    const int X = 46045, Y = 41251, Z = -3440;

    [Fact]
    public async Task Resummon_before_flush_reads_dirty_pet_bag_snapshot()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var owner = await bench.EnterAsync("resum", "Resum",
            items: [new StoredItem(WolfCollar, 1, -1), new StoredItem(WolfFood, 4, -1)],
            x: X, y: Y, z: Z, level: 20);
        await SummonAsync(bench, owner);
        int foodObj = owner.Inventory.Items.Single(i => i.ItemId == WolfFood).ObjectId;
        int collarOid = CollarOf(owner);
        Assert.Null(await Order(bench, owner, SummonCommandKind.GiveItem, item: foodObj, count: 2));
        Assert.Null(await Order(bench, owner, SummonCommandKind.Unsummon));
        owner.Player.CastingUntilMs = 0;
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, collarOid, CancellationToken.None));
        bench.World.ResolvePendingHitNow(owner.Player);
        var pet = bench.World.SummonOfOnStep(owner.Player);
        Assert.NotNull(pet);
        Assert.Equal(2, pet!.Summon!.Pet!.Inventory.CountOf(WolfFood));
        Assert.True(bench.World.TryFlushLedger());
        Assert.True(bench.World.DrainEconomyPersist());
    }

    static int CollarOf(BenchPlayer owner) => owner.Inventory.Items.Single(i => i.ItemId == WolfCollar).ObjectId;

    static async Task SummonAsync(WorldBench bench, BenchPlayer owner)
    {
        owner.Player.CastingUntilMs = 0;
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, CollarOf(owner), CancellationToken.None));
        bench.World.ResolvePendingHitNow(owner.Player);
        Assert.NotNull(bench.World.SummonOfOnStep(owner.Player));
    }

    static Task<string?> Order(WorldBench bench, BenchPlayer owner, SummonCommandKind kind, int item = 0, int count = 0) =>
        bench.World.TrySummonCommandAsync(owner.Session,
            new SummonCommandNetMsg { Kind = kind, ItemObjectId = item, Count = count }, CancellationToken.None);
}