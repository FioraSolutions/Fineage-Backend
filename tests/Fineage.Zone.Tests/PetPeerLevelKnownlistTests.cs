using Fineage.Accounts;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis <c>broadcastNpcInfo</c>: nearby players see pet level on <c>EntitySpawn</c> after level-up.</summary>
public sealed class PetPeerLevelKnownlistTests
{
    const int WolfCollar = 2375;
    const int X = 46045, Y = 41251, Z = -3440;
    static readonly CancellationToken Ct = CancellationToken.None;

    [Fact]
    public async Task Pet_level_up_refreshes_peer_knownlist_spawn_level()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var owner = await bench.EnterAsync("owner", "Owner",
            [new StoredItem(57, 1000, -1), new StoredItem(WolfCollar, 1, -1)],
            level: 20, x: X, y: Y, z: Z);
        var watcher = await bench.EnterAsync("peer", "Peer", x: X + 100, y: Y, z: Z, clearRecorder: false);
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session,
            owner.Inventory.Items.Single(i => i.ItemId == WolfCollar).ObjectId, Ct));
        bench.World.ResolvePendingHitNow(owner.Player);
        var wolf = bench.World.SummonOfOnStep(owner.Player)!;
        Assert.Equal(15, wolf.Level);

        bench.Rec.Calls.Clear();
        long need = bench.World.Pets.ByItem(WolfCollar)!.ExpForLevel(16) - wolf.Summon!.Pet!.Exp;
        bench.World.AddPetExp(owner.Player, need + 1);
        Assert.Equal(16, wolf.Level);

        Assert.Contains(
            bench.Rec.Of(nameof(IWorldEventPublisher.FanoutKnownlistDiff)),
            a => (int)a[0]! == watcher.ObjectId
                 && ((IReadOnlyList<int>)a[1]!).Contains(wolf.ObjectId)
                 && watcher.ObjectId != owner.ObjectId);

        var spawn = NetEnterWorldProjector.BuildNpcSpawn(wolf, new EntityId((ulong)wolf.ObjectId, 1));
        Assert.Equal(16, spawn.Level);
    }
}