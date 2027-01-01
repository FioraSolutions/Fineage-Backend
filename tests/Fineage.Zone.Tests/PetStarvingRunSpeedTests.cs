using Fineage.Accounts;
using Fineage.Net.Contract;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// aCis <c>L2PetInstance.FeedTask</c>: hungry pets walk (<c>setWalking</c>), so <c>getStat().getMoveSpeed()</c> uses walk speed.
/// </summary>
public sealed class PetStarvingRunSpeedTests
{
    const int WolfCollar = 2375;
    const int X = 46045, Y = 41251, Z = -3440;
    static readonly CancellationToken Ct = CancellationToken.None;

    [Fact]
    public async Task Hungry_pet_walks_and_summon_info_speed_matches_move_speed_of()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var owner = await bench.EnterAsync("feeder", "Feeder",
            [new StoredItem(57, 1000, -1), new StoredItem(WolfCollar, 1, -1)],
            level: 20, x: X, y: Y, z: Z);
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session,
            owner.Inventory.Items.Single(i => i.ItemId == WolfCollar).ObjectId, Ct));
        bench.World.ResolvePendingHitNow(owner.Player);
        var wolf = bench.World.SummonOfOnStep(owner.Player)!;
        var pet = wolf.Summon!.Pet!;
        int maxMeal = pet.Template.At(wolf.Level).MaxMeal;
        int hungryThreshold = (int)Math.Ceiling(pet.Template.HungryLimit / 100d * maxMeal);

        Assert.True(wolf.Running);
        float runSpeed = ZoneWorld.MoveSpeedOf(wolf);

        pet.Fed = hungryThreshold - 1;
        bench.World.AdvancePetFeed(owner.Player);

        Assert.False(wolf.Running);
        float walkSpeed = ZoneWorld.MoveSpeedOf(wolf);
        Assert.True(walkSpeed < runSpeed);

        var info = (SummonInfoNetMsg)bench.Rec.Of(nameof(IWorldEventPublisher.FanoutSummonInfo)).Last()[1]!;
        Assert.Equal((int)walkSpeed, info.RunSpeed);
        Assert.Equal(bench.World.BuildSummonOwnerCombatSheet(wolf).RunSpeed, info.RunSpeed);
    }
}