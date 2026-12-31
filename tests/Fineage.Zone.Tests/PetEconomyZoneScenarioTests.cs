using Fineage.Accounts;
using Fineage.Game.Economy;
using Fineage.Net.Contract;
using Fineage.Testing;
using Fineage.Zone.Geo;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>#1574 zone scenarios: decay tombstones, deferred persist, failed commit restore.</summary>
[Trait("Category", "Integration")]
public sealed class PetEconomyZoneScenarioTests
{
    const int WolfCollar = 2375, WolfFood = 2515;
    const int X = 46045, Y = 41251, Z = -3440;

    static (WorldBench Bench, MutableClock Clock) Open(MemoryLedgerJournal? ledgerJournal = null)
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        return (new WorldBench(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            clock: () => clock.Now,
            geo: GeoEngine.Empty,
            html: Fineage.Zone.NpcHtml.NpcHtmlCatalog.LoadDefault(),
            ledgerJournal: ledgerJournal), clock);
    }

    [Fact]
    public async Task Pet_decay_while_inventory_deferred_preserves_delete_until_flush()
    {
        var (bench, clock) = Open();
        var owner = await bench.EnterAsync("defdec", "DefDec",
            items: [new StoredItem(WolfCollar, 1, -1), new StoredItem(WolfFood, 2, -1)],
            x: X, y: Y, z: Z, level: 20);
        await SummonAsync(bench, owner);
        var wolf = bench.World.SummonOfOnStep(owner.Player)!;
        int collarOid = wolf.Summon!.Pet!.ControlObjectId;
        bench.World.StageDeferredInventory(owner.Session, owner.Inventory);
        bench.World.KillSummon(wolf);
        clock.Now = clock.Now.AddMilliseconds(ZoneWorld.PetCorpseMs + 1000);
        bench.World.AdvanceSummons();
        Assert.Null(bench.World.LoadPetOnStep(collarOid));
        Assert.True(bench.World.TryFlushLedger());
        Assert.True(bench.World.DrainEconomyPersist());
        Assert.Null(bench.Store.FindPet(collarOid));
        Assert.Equal(0, owner.Inventory.CountOf(WolfCollar));
        Assert.Equal(2, owner.Inventory.CountOf(WolfFood));
    }

    [Fact]
    public async Task Pet_economy_stale_owner_fence_is_superseded_without_durable_pet_bag()
    {
        var (bench, _) = Open();
        var owner = await bench.EnterAsync("fencew", "FenceW",
            items: [new StoredItem(WolfCollar, 1, -1), new StoredItem(WolfFood, 3, -1)],
            x: X, y: Y, z: Z, level: 20);
        await SummonAsync(bench, owner);
        int collarOid = owner.Inventory.Items.Single(i => i.ItemId == WolfCollar).ObjectId;
        int foodObj = owner.Inventory.Items.Single(i => i.ItemId == WolfFood).ObjectId;

        // Bump the store lease while this session still carries the previous fence (#1581).
        AccountSessionLeaseTestKit.AcquireLease(
            bench.Store, owner.Ticket.Account, owner.Ticket.CharacterId, bench.World.SessionOwner);

        var give = bench.World.ExecuteAsync(owner.Session,
            new SummonCommand(new SummonCommandNetMsg
            {
                Kind = SummonCommandKind.GiveItem,
                ItemObjectId = foodObj,
                Count = 1,
            }),
            CancellationToken.None);
        using var giveBudget = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        bench.World.StepSimulationWithoutEconomyWait();
        Assert.True(
            bench.World.HasDirtyEconomyForCharacter(owner.ObjectId) || bench.World.IsEconomyInFlight(owner.ObjectId),
            "step end should queue the pet bag onto the persist worker");

        while (!give.IsCompleted)
        {
            giveBudget.Token.ThrowIfCancellationRequested();
            bench.World.StepSimulationWithoutEconomyWait();
            await Task.Delay(5, giveBudget.Token);
        }

        Assert.Null(await give);
        Assert.True(bench.World.TryFlushLedger());
        bench.World.DrainEconomyPersist();
        var pet = bench.Store.FindPet(collarOid);
        Assert.True(pet == null || pet.Items.All(i => i.ItemId != WolfFood || i.Count == 0));
    }

    [Fact]
    public async Task Failed_pet_economy_commit_restores_pending_delete()
    {
        var journal = new FlakyLedgerJournal(failuresBeforeSuccess: 0);
        var (bench, clock) = Open(journal);
        var owner = await bench.EnterAsync("petrbz", "PetRb",
            items: [new StoredItem(WolfCollar, 1, -1), new StoredItem(WolfFood, 1, -1)],
            x: X, y: Y, z: Z, level: 20);
        await SummonAsync(bench, owner);
        var wolf = bench.World.SummonOfOnStep(owner.Player)!;
        int collarOid = wolf.Summon!.Pet!.ControlObjectId;
        bench.World.StageDeferredInventory(owner.Session, owner.Inventory);
        bench.World.KillSummon(wolf);
        clock.Now = clock.Now.AddMilliseconds(ZoneWorld.PetCorpseMs + 1000);
        journal.ArmFailures(1);
        bench.World.AdvanceSummons();
        Assert.True(bench.World.DrainEconomyPersist());
        Assert.Null(bench.World.LoadPetOnStep(collarOid));
        if (bench.Store.FindPet(collarOid) != null)
            Assert.False(bench.World.TryFlushLedger());
        Assert.True(bench.World.TryFlushLedger());
        Assert.True(bench.World.DrainEconomyPersist());
        Assert.Null(bench.Store.FindPet(collarOid));
    }

    static async Task SummonAsync(WorldBench bench, BenchPlayer owner)
    {
        int collarOid = owner.Inventory.Items.Single(i => i.ItemId == WolfCollar).ObjectId;
        owner.Player.CastingUntilMs = 0;
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, collarOid, CancellationToken.None));
        bench.World.ResolvePendingHitNow(owner.Player);
        Assert.NotNull(bench.World.SummonOfOnStep(owner.Player));
    }

    sealed class FlakyLedgerJournal(int failuresBeforeSuccess) : MemoryLedgerJournal
    {
        int _failuresLeft = failuresBeforeSuccess;
        int _unflushed;

        internal void ArmFailures(int count) => _failuresLeft = count;

        public override void Append(LedgerEntry entry)
        {
            base.Append(entry);
            _unflushed++;
        }

        public override int PendingFlushCount => _unflushed;

        public override void Flush()
        {
            if (_failuresLeft > 0)
            {
                _failuresLeft--;
                throw new InvalidOperationException("simulated auditable economy ledger flush failure");
            }

            base.Flush();
            _unflushed = 0;
        }
    }
}