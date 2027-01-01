using Fineage.Accounts;
using Fineage.Zone.Combat;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// aCis <c>PlayerStat.addExpAndSp</c>: pet receives the same ratio of SP as exp (<c>petSp</c> subtraction).
/// Integration uses baby buffalo lv1 <c>expType</c> 70 (aCis petdata); the unit test pins the 73 % branch.
/// </summary>
public sealed class PetKillSpShareTests
{
    const int BabyPanpipe = 6648;
    /// <summary>Level 15 mob so a level-20 killer keeps nonzero SP (aCis level-gap does not truncate SP to 0).</summary>
    const int FelimScout = 20010;
    const int X = 46045, Y = 41251, Z = -3440;
    static readonly CancellationToken Ct = CancellationToken.None;

    static async Task<(WorldBench Bench, BenchPlayer Owner, ZoneEntity Baby)> OpenBabyAsync()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var owner = await bench.EnterAsync("sharer", "Sharer",
            [new StoredItem(57, 1000, -1), new StoredItem(BabyPanpipe, 1, -1)],
            level: 20, x: X, y: Y, z: Z);
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session,
            owner.Inventory.Items.Single(i => i.ItemId == BabyPanpipe).ObjectId, Ct));
        bench.World.ResolvePendingHitNow(owner.Player);
        var baby = bench.World.SummonOfOnStep(owner.Player)!;
        return (bench, owner, baby);
    }

    [Fact]
    public void Acis_split_formula_matches_pinned_expType_73()
    {
        var (petExp, petSp) = AcisPetExpSplitRules.Split(73, 1000, 500, ownerDamage: 1, petDamage: 0);
        Assert.Equal(270, petExp);
        Assert.Equal(135, petSp);
    }

    [Fact]
    public async Task Kill_reward_sp_is_reduced_by_pet_share_like_exp()
    {
        var (bench, owner, baby) = await OpenBabyAsync();
        var solo = await bench.EnterAsync("solo", "Solo", level: 20, x: X, y: Y + 300, z: Z);

        int expType = bench.World.Pets.ByItem(BabyPanpipe)!.At(baby.Level).ExpType;
        Assert.True(expType is >= 0 and <= 100);

        var mob = bench.World.SpawnMonsterAt(FelimScout, X + 50, Y, Z);
        mob.DamageBy[owner.ObjectId] = mob.MaxHp;
        int sp0 = owner.Player.Sp;
        bench.World.ApplyQuestKillReward(owner.Player, mob);
        int ownerSpGain = owner.Player.Sp - sp0;

        var mob2 = bench.World.SpawnMonsterAt(FelimScout, X, Y + 350, Z);
        mob2.DamageBy[solo.ObjectId] = mob2.MaxHp;
        int soloSp0 = solo.Player.Sp;
        bench.World.ApplyQuestKillReward(solo.Player, mob2);
        int fullSp = solo.Player.Sp - soloSp0;
        Assert.True(fullSp > 0);

        var (_, petSp) = AcisPetExpSplitRules.Split(expType, 0, fullSp, ownerDamage: 1, petDamage: 0);
        Assert.Equal(fullSp - petSp, ownerSpGain);
    }
}