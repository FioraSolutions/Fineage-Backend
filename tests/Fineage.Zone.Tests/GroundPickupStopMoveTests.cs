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

    static void AssertStopStrictlyBeforeGetItem(NetBridgeRecorder rec, bool requireStop = true)
    {
        var order = rec.Calls.Select(c => c.Method).ToList();
        int getIdx = order.IndexOf(nameof(IWorldEventPublisher.FanoutGetItem));
        Assert.True(getIdx >= 0, "expected GetItem fanout");
        int stopIdx = rec.Calls.FindIndex(c =>
            c.Method == nameof(IWorldEventPublisher.FanoutMoveState) && IsInPlaceMoveStop(c.Args));
        if (requireStop)
            Assert.True(stopIdx >= 0, "expected in-place MoveState stop before GetItem");
        if (stopIdx >= 0)
            Assert.True(stopIdx < getIdx, "stop broadcast must precede GetItem");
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
        AssertStopStrictlyBeforeGetItem(rec);
        var stop = Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutMoveState)), IsInPlaceMoveStop);
        var watchers = (IReadOnlyList<int>)stop[0]!;
        Assert.Contains(observer.ObjectId, watchers);
        Assert.DoesNotContain(player.ObjectId, watchers);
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
        // The approach ETA can land with the pawn already halted; a stop is required only when still MoveActive at pickup.
        AssertStopStrictlyBeforeGetItem(rec, requireStop: false);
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
        AssertStopStrictlyBeforeGetItem(rec);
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

        Assert.False(rec.Of(nameof(IWorldEventPublisher.FanoutMoveState)).Any(IsInPlaceMoveStop));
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