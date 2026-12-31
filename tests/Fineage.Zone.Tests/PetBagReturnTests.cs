using Fineage.Accounts;
using Fineage.Game.Economy;
using Fineage.Game.Services;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.World;
using System.Linq;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis pet-bag return on corpse decay (#1577 PR A): inventory when a slot fits, else ground.</summary>
[Trait("Category", "Integration")]
public sealed class PetBagReturnTests
{
    const int WolfCollar = 2375;
    /// <summary>Non-stackable filler (same as <see cref="CarryLimitTests"/>).</summary>
    const int FishingManual = 7561;
    const int Harvester = 5125;
    const int X = 46045, Y = 41251, Z = -3440;
    static readonly CancellationToken Ct = CancellationToken.None;

    static (WorldBench Bench, MutableClock Clock) Open()
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        return (new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, clock: () => clock.Now), clock);
    }

    static void FillBagToLimit(ZoneEntity player, int fillerItemId = FishingManual)
    {
        int limit = WarehouseRules.InventorySlots(player.Race);
        int need = limit - player.Inventory!.Items.Count;
        Assert.True(need > 0, "starter kit already fills the bag");
        player.Inventory.Add(fillerItemId, need);
        Assert.Equal(limit, player.Inventory.Items.Count);
    }

    static async Task<BenchPlayer> OwnerAsync(WorldBench bench, string name)
    {
        return await bench.EnterAsync(
            name.ToLowerInvariant(),
            name,
            [new(57, 1000, -1), new(WolfCollar, 1, -1), new(FishingManual, 1, -1), new(FishingManual, 1, -1)],
            level: 20,
            x: X,
            y: Y,
            z: Z);
    }

    static async Task<ZoneEntity> SummonAsync(WorldBench bench, BenchPlayer owner)
    {
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, CollarOf(owner), Ct));
        bench.World.ResolvePendingHitNow(owner.Player);
        var wolf = bench.World.SummonOfOnStep(owner.Player);
        Assert.NotNull(wolf);
        return wolf!;
    }

    static int CollarOf(BenchPlayer owner) =>
        owner.Inventory.Items.Single(i => i.ItemId == WolfCollar).ObjectId;

    [Fact]
    public async Task Corpse_decay_posts_one_PetBagReturn_and_drops_bag_to_ground_when_inventory_is_full()
    {
        var (bench, clock) = Open();
        var owner = await OwnerAsync(bench, "DecayDrop");
        var wolf = await SummonAsync(bench, owner);
        var pet = wolf.Summon!.Pet!;
        foreach (var manual in owner.Inventory.Items.Where(i => i.ItemId == FishingManual).ToArray())
        {
            Assert.Null(await bench.World.TrySummonCommandAsync(owner.Session,
                new SummonCommandNetMsg
                {
                    Kind = SummonCommandKind.GiveItem,
                    ItemObjectId = manual.ObjectId,
                    Count = 1
                },
                Ct));
        }

        Assert.Equal(2, pet.Inventory.Items.Count(i => i.ItemId == FishingManual));
        int need = WarehouseRules.InventorySlots(owner.Player.Race) - owner.Player.Inventory!.Items.Count;
        owner.Player.Inventory.Add(Harvester, need);
        Assert.Equal(WarehouseRules.InventorySlots(owner.Player.Race), owner.Player.Inventory.Items.Count);

        int ledgerBefore = bench.Ledger.Entries.Count;
        bench.World.KillSummon(wolf);
        Assert.True(wolf.Dead);
        clock.Now = clock.Now.AddMilliseconds(ZoneWorld.PetCorpseMs + 1000);
        bench.World.AdvanceSummons();

        Assert.Null(bench.World.SummonOfOnStep(owner.Player));
        Assert.Equal(0, owner.Inventory.CountOf(WolfCollar));
        Assert.Equal(0, owner.Inventory.CountOf(FishingManual));
        Assert.Equal(2, bench.World.GroundItemCount());
        Assert.All(bench.World.GroundObjectIds(), id =>
        {
            Assert.True(bench.World.TryGetEntityById(id, out var ground));
            Assert.Equal(FishingManual, ground.GroundItemId);
            Assert.Equal(1, ground.GroundCount);
        });
        Assert.Null(bench.Store.FindPet(pet.ControlObjectId));

        var returned = Assert.Single(
            bench.Ledger.Entries.Skip(ledgerBefore),
            e => e.Transaction.Kind == LedgerTxKind.PetBagReturn);
        Assert.Equal(pet.ControlObjectId, returned.Transaction.Reference);
        Assert.Equal(2, returned.Transaction.Postings.Count(p => p.Account.Owner == LedgerOwnerKind.Pet && p.Amount < 0));
        Assert.Equal(2, returned.Transaction.Postings.Count(p => p.Account.Container == LedgerContainer.Ground && p.Amount > 0));
    }
}