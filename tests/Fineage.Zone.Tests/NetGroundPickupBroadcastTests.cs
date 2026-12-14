using Fineage.Protocol;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>#2189 GetItem broadcast. Not Category=Integration so it runs in the fast CI filter.</summary>
public sealed class NetGroundPickupBroadcastTests
{
    const int Adena = 57;

    /// <summary>
    /// #2189, Mobius <c>Item.pickupMe</c> (Item.java:249): <c>creature.broadcastPacket(new GetItem(this, creature.getObjectId()))</c>.
    /// Observers who know the ground item must be told WHO picked it up (so the picker's pickup motion plays on their
    /// client), and the GetItem must go out before the despawn.
    /// </summary>
    [Fact]
    public async Task Pickup_tells_the_picker_and_observers_who_took_the_item_before_the_despawn()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync();
        player.Inventory!.Add(Adena, 1000);
        player.Inventory.DiscardChanges();
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        var (_, observer) = await kit.EnterAsync();
        var stack = player.Inventory!.FindByItemId(Adena)!;
        Assert.Null(await kit.World.TryDropItemAsync(session, stack.ObjectId, 100, player.X + 40, player.Y, player.Z, CancellationToken.None));
        int groundId = ((DropItemMsg)rec.Of(nameof(IWorldEventPublisher.FanoutDropItem))[0][1]!).ObjectId;
        Assert.Contains(groundId, observer.Knownlist);
        Assert.True(kit.World.TryGetEntityById(groundId, out var ground));

        rec.Calls.Clear();
        Assert.Null(await kit.World.TryPickupAsync(session, groundId, CancellationToken.None));

        var get = Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutGetItem)));
        var audience = (IReadOnlyList<int>)get[0]!;
        Assert.Contains(player.ObjectId, audience);
        Assert.Contains(observer.ObjectId, audience);
        Assert.Equal(player.ObjectId, (int)get[1]!);
        Assert.Equal(groundId, (int)get[2]!);
        Assert.Equal((ground!.X, ground.Y, ground.Z), ((int)get[3]!, (int)get[4]!, (int)get[5]!));
        var order = rec.Calls.Select(c => c.Method).ToList();
        Assert.True(order.IndexOf(nameof(IWorldEventPublisher.FanoutGetItem)) < order.IndexOf(nameof(IWorldEventPublisher.FanoutEntityDespawn)),
            "GetItem must precede EntityDespawn");
    }
}
