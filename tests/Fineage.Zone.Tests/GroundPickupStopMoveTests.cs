using Fineage.Protocol;
using Fineage.Zone;
using Fineage.Zone.Combat;
using Fineage.Zone.Drops;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Mobius / aCis <c>Player.doPickupItem</c>: <c>StopMove</c> before <c>pickupMe</c> / GetItem when the pawn was still running.
/// Refs FioraSolutions/Fineage#2973.
/// </summary>
public sealed class GroundPickupStopMoveTests
{
    const int Adena = 57;

    static int Coord(object? value) => value switch
    {
        int i => i,
        uint u => (int)u,
        _ => Convert.ToInt32(value)
    };

    static bool IsInPlaceMoveStop(IReadOnlyList<object?> args) =>
        args.Count >= 10
        && Coord(args[3]) == Coord(args[6])
        && Coord(args[4]) == Coord(args[7])
        && Coord(args[5]) == Coord(args[8]);

    static bool IsOwnerOnlyAudience(IReadOnlyList<int> watchers, int ownerId) =>
        watchers.Count == 1 && watchers[0] == ownerId;

    static List<object?[]> OwnerInPlaceStops(NetBridgeRecorder rec, int ownerId) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutMoveState))
            .Where(a => IsInPlaceMoveStop(a) && IsOwnerOnlyAudience((IReadOnlyList<int>)a[0]!, ownerId))
            .ToList();

    static void AssertStopStrictlyBeforeGetItem(NetBridgeRecorder rec, int ownerId, bool requireStop = true)
    {
        var order = rec.Calls.Select(c => c.Method).ToList();
        int getIdx = order.IndexOf(nameof(IWorldEventPublisher.FanoutGetItem));
        Assert.True(getIdx >= 0, "expected GetItem fanout");

        var ownerStops = OwnerInPlaceStops(rec, ownerId);
        if (requireStop)
        {
            Assert.Single(ownerStops);
            int ownerStopIdx = rec.Calls.FindIndex(c =>
                c.Method == nameof(IWorldEventPublisher.FanoutMoveState)
                && IsInPlaceMoveStop(c.Args)
                && IsOwnerOnlyAudience((IReadOnlyList<int>)c.Args[0]!, ownerId));
            Assert.True(ownerStopIdx >= 0);
            Assert.True(ownerStopIdx < getIdx, "owner stop broadcast must precede GetItem");
        }
        else
            Assert.Empty(ownerStops);

        int peerStopIdx = rec.Calls.FindIndex(c =>
            c.Method == nameof(IWorldEventPublisher.FanoutMoveState)
            && IsInPlaceMoveStop(c.Args)
            && !IsOwnerOnlyAudience((IReadOnlyList<int>)c.Args[0]!, ownerId));
        if (requireStop)
            Assert.True(peerStopIdx >= 0, "expected peer in-place MoveState stop before GetItem");
        if (peerStopIdx >= 0)
            Assert.True(peerStopIdx < getIdx, "peer stop broadcast must precede GetItem");

        int despawnIdx = order.IndexOf(nameof(IWorldEventPublisher.FanoutEntityDespawn));
        if (despawnIdx >= 0)
            Assert.True(getIdx < despawnIdx, "GetItem must precede EntityDespawn");
    }

    static async Task StartRunInPlaceAsync(NetTestKit kit, ZoneSession session, ZoneEntity player)
    {
        player.Running = true;
        Assert.Null(await kit.World.TryMoveAsync(session, player.X + 5000, player.Y, player.Z, CancellationToken.None));
        Assert.True(player.MoveActive);
    }

    [Fact]
    public async Task Moving_player_in_range_stops_before_GetItem()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync();
        player.Inventory!.Add(Adena, 100);
        player.Inventory.DiscardChanges();
        var (_, observer) = await kit.EnterAsync();
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;

        var stack = player.Inventory.FindByItemId(Adena)!;
        Assert.Null(await kit.World.TryDropItemAsync(session, stack.ObjectId, 10, player.X + 20, player.Y, player.Z,
            CancellationToken.None));
        int ground = ((DropItemMsg)rec.Of(nameof(IWorldEventPublisher.FanoutDropItem))[0][1]!).ObjectId;
        Assert.Contains(ground, observer.Knownlist);

        await StartRunInPlaceAsync(kit, session, player);
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryPickupAsync(session, ground, CancellationToken.None));

        Assert.False(player.MoveActive);
        AssertStopStrictlyBeforeGetItem(rec, player.ObjectId);
        var peerStop = Assert.Single(
            rec.Of(nameof(IWorldEventPublisher.FanoutMoveState)),
            a => IsInPlaceMoveStop(a) && !IsOwnerOnlyAudience((IReadOnlyList<int>)a[0]!, player.ObjectId));
        Assert.Contains(observer.ObjectId, (IReadOnlyList<int>)peerStop[0]!);
        Assert.DoesNotContain(player.ObjectId, (IReadOnlyList<int>)peerStop[0]!);
    }

    [Fact]
    public async Task Run_in_pickup_stops_before_GetItem_on_arrival()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync();
        player.Inventory!.Add(Adena, 1000);
        player.Inventory.DiscardChanges();
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;

        Assert.Null(await kit.World.TryDropItemAsync(
            session, player.Inventory.FindByItemId(Adena)!.ObjectId, 10, player.X + 100, player.Y, player.Z,
            CancellationToken.None));
        int groundId = ((DropItemMsg)rec.Of(nameof(IWorldEventPublisher.FanoutDropItem))[0][1]!).ObjectId;

        player.X -= 400;
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryPickupAsync(session, groundId, CancellationToken.None));
        Assert.True(player.MoveActive);
        Assert.Equal(groundId, player.Intent.PendingPickupId);

        Assert.True(kit.World.TryGetEntityById(groundId, out var ground));
        kit.AdvanceToTickCovering(player.Intent.PendingPickupAtUnixMs);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);

        Assert.True(ZoneCombat.InPickupRange(player.X, player.Y, ground.X, ground.Y));
        Assert.False(kit.World.TryGetEntityById(groundId, out _));

        Assert.False(player.MoveActive);
        AssertStopStrictlyBeforeGetItem(rec, player.ObjectId, requireStop: false);
    }

    [Fact]
    public async Task Run_in_pickup_while_still_moving_on_arrival_sends_owner_stop_before_GetItem()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync();
        await kit.EnterAsync();
        player.Inventory!.Add(Adena, 1000);
        player.Inventory.DiscardChanges();
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;

        Assert.Null(await kit.World.TryDropItemAsync(
            session, player.Inventory.FindByItemId(Adena)!.ObjectId, 10, player.X + 40, player.Y, player.Z,
            CancellationToken.None));
        int groundId = ((DropItemMsg)rec.Of(nameof(IWorldEventPublisher.FanoutDropItem))[0][1]!).ObjectId;
        Assert.True(kit.World.TryGetEntityById(groundId, out var ground));

        player.X -= 120;
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryPickupAsync(session, groundId, CancellationToken.None));
        Assert.True(player.MoveActive);
        Assert.True(player.Intent.PendingPickupAtUnixMs > kit.Now.ToUnixTimeMilliseconds());

        for (int i = 0;
             i < 80
             && player.Intent.PendingPickupId > 0
             && (!ZoneCombat.InPickupRange(player.X, player.Y, ground.X, ground.Y) || !player.MoveActive);
             i++)
            kit.World.StepSimulationWithoutEconomyWait();

        Assert.True(player.MoveActive, "approach should still be running when the run-in pickup completes");
        Assert.True(ZoneCombat.InPickupRange(player.X, player.Y, ground.X, ground.Y));
        Assert.Equal(groundId, player.Intent.PendingPickupId);

        rec.Calls.Clear();
        // Complete the scheduled run-in while still en route (in pickup range, not at approach ETA).
        Assert.Null(await kit.World.TryPickupAsync(session, groundId, CancellationToken.None));

        Assert.False(kit.World.TryGetEntityById(groundId, out _));
        Assert.False(player.MoveActive);
        AssertStopStrictlyBeforeGetItem(rec, player.ObjectId, requireStop: true);
    }

    [Fact]
    public async Task Herb_pickup_while_moving_stops_before_GetItem()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 18);
        await kit.EnterAsync(classId: 18);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;

        int ground = kit.World.PlaceGround(player, 8600);
        await StartRunInPlaceAsync(kit, session, player);
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryPickupAsync(session, ground, CancellationToken.None));

        Assert.False(player.MoveActive);
        AssertStopStrictlyBeforeGetItem(rec, player.ObjectId);
        Assert.False(kit.World.GroundObjectExists(ground));
    }

    [Fact]
    public async Task Standing_pickup_emits_no_in_place_stop()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync();
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;

        int ground = kit.World.PlaceGround(player, Adena);
        Assert.False(player.MoveActive);
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryPickupAsync(session, ground, CancellationToken.None));

        Assert.Empty(OwnerInPlaceStops(rec, player.ObjectId));
        Assert.DoesNotContain(rec.Calls, c =>
            c.Method == nameof(IWorldEventPublisher.FanoutMoveState) && IsInPlaceMoveStop(c.Args));
        Assert.Contains(rec.Calls, c => c.Method == nameof(IWorldEventPublisher.FanoutGetItem));
    }

    [Fact]
    public async Task Auto_loot_death_drop_while_moving_sends_no_GetItem_and_keeps_move()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, rates: new ZoneRates { AutoLoot = true });
        var (session, killer) = await kit.EnterAsync();
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;

        await StartRunInPlaceAsync(kit, session, killer);
        rec.Calls.Clear();

        kit.World.DropDeathLoot(MobiusDropTestSeed.TrainingHallGremlinNpcId, killer.X, killer.Y, killer.Z, killer);

        Assert.True(killer.MoveActive);
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutGetItem)));
        Assert.DoesNotContain(rec.Calls, c =>
            c.Method == nameof(IWorldEventPublisher.FanoutMoveState) && IsInPlaceMoveStop(c.Args));
    }
}