using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Mobius RequestDropItem / AI_INTENTION_PICK_UP on Net: far drops are refused with SysMsg 151 and the bag row
/// re-sent; near drops land a ground item visible to the dropper; pickups merge stacks as Modify (client applies
/// without relog) and far pickups run in first.
/// </summary>
[Trait("Category", "Integration")]
public sealed class NetGroundItemTests
{
    const int Adena = 57;

    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player, NetBridgeRecorder Rec)> SetupAsync()
    {
        var kit = new NetTestKit();
        var (session, player) = await kit.EnterAsync();
        player.Inventory!.Add(Adena, 1000);
        // The fixture add is not an action. Drop it from the journal so the action under test publishes only its own rows.
        player.Inventory.DiscardChanges();
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        return (kit, session, player, rec);
    }

    static List<InventoryUpdateEntryMsg> InvRows(NetBridgeRecorder rec) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutInventoryUpdate))
            .SelectMany(a => ((InventoryUpdateMsg)a[1]!).Changes).ToList();

    static List<int> SysIds(NetBridgeRecorder rec) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)).Select(a => ((SystemMessageMsg)a[1]!).Id).ToList();

    /// <summary>
    /// Mobius <c>RequestDestroyItem</c>: the trash-basket action. The slot is deleted outright, and unlike a
    /// drop it must not litter a ground stack the player would then have to walk over and pick back up.
    /// </summary>
    [Fact]
    public async Task Destroying_an_item_shrinks_the_stack_and_leaves_nothing_on_the_ground()
    {
        var (kit, session, player, rec) = await SetupAsync();
        var stack = player.Inventory!.FindByItemId(Adena)!;

        Assert.Null(await kit.World.TryDestroyItemAsync(session, stack.ObjectId, 400, CancellationToken.None));

        Assert.Equal(600, stack.Count);
        Assert.Contains(InvRows(rec), r => r.ObjectId == stack.ObjectId && r.Count == 600);
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutDropItem)));
    }

    [Fact]
    public async Task Destroying_the_last_of_a_stack_removes_the_row()
    {
        var (kit, session, player, rec) = await SetupAsync();
        var stack = player.Inventory!.FindByItemId(Adena)!;

        Assert.Null(await kit.World.TryDestroyItemAsync(session, stack.ObjectId, 1000, CancellationToken.None));

        Assert.Null(player.Inventory.Find(stack.ObjectId));
        Assert.Contains(InvRows(rec), r => r.ObjectId == stack.ObjectId && r.Change == InventoryChange.Remove);
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutDropItem)));
    }

    [Fact]
    public async Task Destroying_more_than_the_stack_holds_is_refused()
    {
        var (kit, session, player, rec) = await SetupAsync();
        var stack = player.Inventory!.FindByItemId(Adena)!;

        string? err = await kit.World.TryDestroyItemAsync(session, stack.ObjectId, 5000, CancellationToken.None);

        Assert.NotNull(err);
        Assert.Equal(1000, stack.Count);
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutInventoryUpdate)));
    }

    [Fact]
    public async Task Second_destroy_of_a_removed_stack_cannot_invent_another_removal()
    {
        var (kit, session, player, rec) = await SetupAsync();
        var stack = player.Inventory!.FindByItemId(Adena)!;
        int objectId = stack.ObjectId;

        Assert.Null(await kit.World.TryDestroyItemAsync(session, objectId, 1000, CancellationToken.None));
        Assert.Null(player.Inventory.Find(objectId));
        int updates = rec.Of(nameof(IWorldEventPublisher.FanoutInventoryUpdate)).Count;

        string? err = await kit.World.TryDestroyItemAsync(session, objectId, 1, CancellationToken.None);
        Assert.NotNull(err);
        Assert.Equal(updates, rec.Of(nameof(IWorldEventPublisher.FanoutInventoryUpdate)).Count);
        Assert.Null(player.Inventory.FindByItemId(Adena));
    }

    [Fact]
    public async Task Far_drop_is_refused_with_151_and_bag_row_resent()
    {
        var (kit, session, player, rec) = await SetupAsync();
        var stack = player.Inventory!.FindByItemId(Adena)!;

        string? err = await kit.World.TryDropItemAsync(session, stack.ObjectId, 100, player.X + 600, player.Y, player.Z, CancellationToken.None);

        Assert.Equal("range", err);
        Assert.Equal(1000, stack.Count);
        Assert.Contains(ZoneWorld.SysMsgDiscardTooFar, SysIds(rec));
        Assert.Contains(InvRows(rec), r => r.ObjectId == stack.ObjectId && r.Count == 1000 && r.Change == InventoryChange.Modify);
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutDropItem)));
    }

    [Fact]
    public async Task Near_drop_lands_ground_item_for_dropper_and_pickup_merges_as_modify()
    {
        var (kit, session, player, rec) = await SetupAsync();
        var stack = player.Inventory!.FindByItemId(Adena)!;

        Assert.Null(await kit.World.TryDropItemAsync(session, stack.ObjectId, 100, player.X + 40, player.Y, player.Z, CancellationToken.None));
        Assert.Equal(900, stack.Count);
        var drop = (DropItemMsg)Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutDropItem)))[1]!;
        Assert.Equal(Adena, drop.ItemId);
        Assert.Equal(100, drop.Count);
        int groundId = drop.ObjectId;
        Assert.Contains(groundId, player.Knownlist);

        rec.Calls.Clear();
        Assert.Null(await kit.World.TryPickupAsync(session, groundId, CancellationToken.None));
        Assert.Equal(1000, stack.Count);
        var row = Assert.Single(InvRows(rec));
        Assert.Equal(stack.ObjectId, row.ObjectId);
        Assert.Equal(InventoryChange.Modify, row.Change); // Add for a held objectId is ignored by the client
        Assert.Equal(1000, row.Count);
        Assert.Contains(ZoneWorld.SysMsgObtainedAdena, SysIds(rec));
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutEntityDespawn)));
        Assert.False(kit.World.TryGetEntityById(groundId, out _));
    }

    /// <summary>
    /// #2189, Mobius <c>Item.pickupMe</c> (Item.java:249): <c>creature.broadcastPacket(new GetItem(this, creature.getObjectId()))</c>.
    /// Observers who know the ground item must be told WHO picked it up (so the picker's pickup motion plays on their
    /// client), and the GetItem must go out before the despawn.
    /// </summary>
    [Fact]
    public async Task Pickup_tells_the_picker_and_observers_who_took_the_item_before_the_despawn()
    {
        var (kit, session, player, rec) = await SetupAsync();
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

    [Fact]
    public async Task Far_pickup_runs_in_then_picks_up_on_arrival()
    {
        var (kit, session, player, rec) = await SetupAsync();
        var stack = player.Inventory!.FindByItemId(Adena)!;
        Assert.Null(await kit.World.TryDropItemAsync(session, stack.ObjectId, 100, player.X + 100, player.Y, player.Z, CancellationToken.None));
        int groundId = ((DropItemMsg)rec.Of(nameof(IWorldEventPublisher.FanoutDropItem))[0][1]!).ObjectId;

        // Walk away 400u — far outside the 45u Mobius pickup gate.
        Assert.True(kit.World.TryGetEntityById(groundId, out var ground));
        player.X -= 400;
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryPickupAsync(session, groundId, CancellationToken.None));
        Assert.Equal(900, stack.Count);
        Assert.True(player.MoveActive);
        Assert.Equal(groundId, player.Intent.PendingPickupId);
        Assert.Empty(InvRows(rec));

        kit.AdvanceToTickCovering(player.Intent.PendingPickupAtUnixMs);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);

        Assert.Equal(1000, stack.Count);
        Assert.True(ZoneCombat.InPickupRange(player.X, player.Y, ground.X, ground.Y));
        Assert.False(kit.World.TryGetEntityById(groundId, out _));

        // The InventoryUpdate is published from the economy commit completion, not inside the tick: the bag is
        // saved first and the client is told only once that write is durable. Drain the worker like a live step
        // boundary does, then the row is on the wire.
        Assert.True(kit.World.DrainEconomyPersistForTests());
        Assert.Contains(InvRows(rec), r => r.ObjectId == stack.ObjectId && r.Count == 1000);
    }

    /// <summary>
    /// Task 4 regression: a looted piece that is not already carried must land in the bag as a new row.
    /// The client only renders an <c>Add</c> whose objectId it does not hold yet, so the wire row has to carry
    /// the freshly allocated objectId, itemId and count — this is what makes the item appear in the window.
    /// </summary>
    [Fact]
    public async Task Picked_up_new_item_appears_in_the_bag_as_an_add_row()
    {
        var (kit, session, player, rec) = await SetupAsync();
        const int Harvester = 5125; // non-stackable etc item: one bag slot, never merges
        int ground = kit.World.PlaceGroundForTest(player, Harvester);

        Assert.Null(await kit.World.TryPickupAsync(session, ground, CancellationToken.None));

        var held = Assert.Single(player.Inventory!.Items, i => i.ItemId == Harvester);
        var row = Assert.Single(InvRows(rec));
        Assert.Equal(InventoryChange.Add, row.Change);
        Assert.Equal(held.ObjectId, row.ObjectId);
        Assert.Equal(Harvester, row.ItemId);
        Assert.Equal(1, row.Count);
        Assert.False(kit.World.TryGetEntityById(ground, out _));
    }

    /// <summary>
    /// Task 3 regression: loot 60u away is outside the Mobius gate (45 = moveToPawn 36 + player collision 9),
    /// so the click must start a run instead of teleporting the item into the bag.
    /// </summary>
    [Fact]
    public async Task Item_just_outside_the_45u_gate_is_walked_to_first()
    {
        var (kit, session, player, rec) = await SetupAsync();
        Assert.Null(await kit.World.TryDropItemAsync(session, player.Inventory!.FindByItemId(Adena)!.ObjectId, 10, player.X + 60, player.Y, player.Z, CancellationToken.None));
        int groundId = ((DropItemMsg)rec.Of(nameof(IWorldEventPublisher.FanoutDropItem))[0][1]!).ObjectId;
        Assert.True(kit.World.TryGetEntityById(groundId, out var ground));

        rec.Calls.Clear();
        var stack = player.Inventory.FindByItemId(Adena)!;
        int before = stack.Count;

        Assert.Null(await kit.World.TryPickupAsync(session, groundId, CancellationToken.None));
        Assert.Equal(before, stack.Count);
        Assert.True(player.MoveActive);
        Assert.Equal(groundId, player.Intent.PendingPickupId);
        Assert.Empty(InvRows(rec));

        kit.AdvanceToTickCovering(player.Intent.PendingPickupAtUnixMs);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);

        Assert.Equal(before + 10, stack.Count);
        Assert.True(ZoneCombat.InPickupRange(player.X, player.Y, ground.X, ground.Y));
        Assert.False(kit.World.TryGetEntityById(groundId, out _));
    }
}
