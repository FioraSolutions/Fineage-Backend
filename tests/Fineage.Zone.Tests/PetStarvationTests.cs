using Fineage.Accounts;
using Fineage.Game.Economy;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.World;
using System.Linq;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis <c>L2PetInstance.FeedTask</c> permanent loss (#1577 PR B).</summary>
[Trait("Category", "Integration")]
public sealed class PetStarvationTests
{
    const int WolfCollar = 2375;
    const int WolfFood = 2515;
    const int X = 46045, Y = 41251, Z = -3440;
    static readonly CancellationToken Ct = CancellationToken.None;

    static (WorldBench Bench, MutableClock Clock) Open()
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        return (new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, clock: () => clock.Now), clock);
    }

    static async Task<BenchPlayer> OwnerAsync(WorldBench bench, string name, params StoredItem[] extra)
    {
        var items = new List<StoredItem> { new(57, 1000, -1), new(WolfCollar, 1, -1) };
        items.AddRange(extra);
        return await bench.EnterAsync(name.ToLowerInvariant(), name, items.ToArray(), level: 20, x: X, y: Y, z: Z);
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

    static async Task<string?> Unsummon(BenchPlayer owner, WorldBench bench) =>
        await bench.World.TrySummonCommandAsync(owner.Session,
            new SummonCommandNetMsg { Kind = SummonCommandKind.Unsummon }, Ct);

    [Fact]
    public async Task At_zero_feed_a_warning_precedes_permanent_loss_not_unsummon()
    {
        var (bench, _) = Open();
        var owner = await OwnerAsync(bench, "Starve");
        var wolf = await SummonAsync(bench, owner);
        int collar = CollarOf(owner);
        var pet = wolf.Summon!.Pet!;
        const int maxZeroFedAttempts = 100;
        bool sawVeryHungryWhileAlive = false;
        for (int attempt = 0; attempt < maxZeroFedAttempts && !sawVeryHungryWhileAlive; attempt++)
        {
            if (bench.World.SummonOfOnStep(owner.Player) == null)
            {
                wolf = await SummonAsync(bench, owner);
                pet = wolf.Summon!.Pet!;
                collar = CollarOf(owner);
            }

            pet.Fed = 1;
            int linesBefore = Lines(bench).Count;
            bench.World.AdvancePetFeed(owner.Player);
            bool newVeryHungry = Lines(bench).Skip(linesBefore).Any(l => l.Id == ZoneWorld.SysMsgPetVeryHungry);
            if (pet.Fed == 0 && bench.World.SummonOfOnStep(owner.Player) != null && newVeryHungry)
                sawVeryHungryWhileAlive = true;
        }

        Assert.True(sawVeryHungryWhileAlive);
        Assert.Equal(0, pet.Fed);
        Assert.NotNull(bench.World.SummonOfOnStep(owner.Player));

        for (int i = 0; i < 500 && bench.World.SummonOfOnStep(owner.Player) != null; i++)
            bench.World.AdvancePetFeed(owner.Player);

        Assert.Null(bench.World.SummonOfOnStep(owner.Player));
        Assert.Equal(0, owner.Inventory.CountOf(WolfCollar));
        Assert.Null(bench.Store.FindPet(collar));
        Assert.Contains(Lines(bench), l => l.Id == ZoneWorld.SysMsgPetLeftStarving);
        Assert.Equal(ZoneWorld.SysMsgItemDisappeared, Lines(bench).Last().Id);
        var lossTx = Assert.Single(bench.Ledger.Entries, e => e.Transaction.Kind == LedgerTxKind.PetBagReturn);
        Assert.Equal(collar, lossTx.Transaction.Reference);
    }

    [Fact]
    public async Task Below_ten_percent_max_feed_emits_careful_warning_before_loss()
    {
        var (bench, _) = Open();
        var owner = await OwnerAsync(bench, "LowFed");
        var wolf = await SummonAsync(bench, owner);
        var pet = wolf.Summon!.Pet!;
        var levelRow = bench.World.Pets.ByItem(WolfCollar)!.At(wolf.Level);
        int max = levelRow.MaxMeal;
        int lowThreshold = (int)(ZoneWorld.PetStarvationLowFedFraction * max);
        pet.Fed = lowThreshold + levelRow.MealNormal - 1;

        // aCis FeedTask can roll pet leave on the same tick as the careful warning (3%); keep advancing
        // until the careful line appears or we prove starvation logic never emits it.
        const int maxTicks = 200;
        bool sawCareful = false;
        for (int tick = 0; tick < maxTicks && bench.World.SummonOfOnStep(owner.Player) != null; tick++)
        {
            bench.World.AdvancePetFeed(owner.Player);
            if (Lines(bench).Any(l => l.Id == ZoneWorld.SysMsgPetVeryHungryCareful))
            {
                sawCareful = true;
                break;
            }
        }

        Assert.NotNull(bench.World.SummonOfOnStep(owner.Player));
        Assert.True(sawCareful);
        Assert.True(pet.Fed > 0 && pet.Fed < lowThreshold);
    }

    [Fact]
    public async Task Meal_does_not_drop_while_pet_is_unsummoned()
    {
        var (bench, clock) = Open();
        var owner = await OwnerAsync(bench, "OfflineFed");
        var wolf = await SummonAsync(bench, owner);
        int fed = 900;
        wolf.Summon!.Pet!.Fed = fed;
        Assert.Null(await Unsummon(owner, bench));

        clock.Now = clock.Now.AddHours(2);
        for (int i = 0; i < 50; i++)
            bench.World.AdvanceSummons();

        var stored = bench.Store.FindPet(CollarOf(owner));
        Assert.NotNull(stored);
        Assert.Equal(fed, stored.Fed);

        var again = await SummonAsync(bench, owner);
        Assert.Equal(fed, again.Summon!.Pet!.Fed);
    }

    [Fact]
    public async Task Starving_pet_still_refuses_orders_with_1864_until_lost()
    {
        var (bench, _) = Open();
        var owner = await OwnerAsync(bench, "HungryCmd");
        var wolf = await SummonAsync(bench, owner);
        wolf.Summon!.Pet!.Fed = 0;

        Assert.Null(await bench.World.TrySummonCommandAsync(owner.Session,
            new SummonCommandNetMsg { Kind = SummonCommandKind.Stay }, Ct));
        Assert.Equal(ZoneWorld.SysMsgPetUnresponsive, Lines(bench).Last().Id);
        Assert.NotNull(bench.World.SummonOfOnStep(owner.Player));
    }

    static List<SystemMessageMsg> Lines(WorldBench bench) =>
        bench.Rec.Of("FanoutSystemMessage").Select(args => (SystemMessageMsg)args[1]!).ToList();
}