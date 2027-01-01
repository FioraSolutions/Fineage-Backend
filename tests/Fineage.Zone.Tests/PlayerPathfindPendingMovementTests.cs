using System.Reflection;
using Fineage.Zone.Geo;
using Fineage.Zone.Movement;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// FIN-945: a geo-blocked player move must wait for <c>npc.paths</c> without walking the MoveCheck clip first,
/// matching <see cref="ZoneWorld.StartNpcMove"/>.
/// </summary>
public sealed class PlayerPathfindPendingMovementTests
{
    const int Px = 8;
    const int Py = 40;
    const int Pz = 96;

    static GeoEngine FlatWithWall()
    {
        var region = GeoEngine.Region.Flat1(96);
        region.SetComplexBlock(1, 0, (cx, cy) =>
        {
            byte n = GeoEngine.All;
            if (cx == 3) n = (byte)(n & ~GeoEngine.East);
            if (cx == 4) n = (byte)(n & ~GeoEngine.West);
            return (96, n);
        });
        var geo = new GeoEngine();
        geo.SetRegion(20, 18, region);
        return geo;
    }

    static int WallClipDestX(GeoEngine geo)
    {
        var (x, _, _) = geo.MoveCheck(Px, Py, Pz, 400, Py, Pz, out bool blocked);
        Assert.True(blocked);
        return x;
    }

    static void Relocate(ZoneWorld world, ZoneEntity player, int x, int y, int z)
    {
        var method = typeof(ZoneWorld).GetMethod("Relocate", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);
        method!.Invoke(world, [player, x, y, z, (int?)null, true, (int?)null, true]);
    }

    [Fact]
    public async Task Blocked_move_waits_without_committing_the_MoveCheck_clip()
    {
        var geo = FlatWithWall();
        int clipX = WallClipDestX(geo);
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, geo: geo);
        var p = await bench.EnterAsync(classId: 0, race: 0, x: Px, y: Py, z: Pz, clearRecorder: true);

        Assert.Null(await bench.World.TryMoveAsync(p.Session, 400, Py, Pz, CancellationToken.None));

        Assert.True(p.Player.PathfindPending);
        Assert.False(p.Player.MoveActive);
        Assert.Equal(Px, p.Player.X);
        Assert.NotEqual(clipX, p.Player.MoveDestX);
        Assert.Empty(bench.Rec.Of(nameof(IWorldEventPublisher.FanoutMoveState)));
    }

    [Fact]
    public async Task Resolved_route_starts_from_the_waiting_position()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, geo: FlatWithWall());
        var p = await bench.EnterAsync(classId: 0, race: 0, x: Px, y: Py, z: Pz, clearRecorder: true);

        Assert.Null(await bench.World.TryMoveAsync(p.Session, 400, Py, Pz, CancellationToken.None));
        Assert.True(p.Player.PathfindPending);

        bench.World.RunSimulationStep();

        Assert.False(p.Player.PathfindPending);
        Assert.True(p.Player.MoveActive || p.Player.MovePath.Count > 0);
        Assert.Equal(Px, p.Player.X);

        var fanouts = bench.Rec.Of(nameof(IWorldEventPublisher.FanoutMoveState));
        Assert.NotEmpty(fanouts);
        var leg = fanouts[^1];
        Assert.Equal(Px, leg[3]);
        Assert.Equal(Py, leg[4]);
        Assert.Equal(Pz, leg[5]);
        Assert.NotEqual(Px, leg[6]);
    }

    [Fact]
    public async Task Open_ground_move_does_not_queue_pathfind()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, geo: FlatWithWall());
        var p = await bench.EnterAsync(classId: 0, race: 0, x: Px, y: Py, z: Pz);

        Assert.Null(await bench.World.TryMoveAsync(p.Session, 150, 400, Pz, CancellationToken.None));

        Assert.False(p.Player.PathfindPending);
        Assert.True(p.Player.MoveActive);
        Assert.Equal(150, p.Player.MoveDestX);
        Assert.Equal(400, p.Player.MoveDestY);
    }

    [Fact]
    public async Task Stop_move_cancels_pending_pathfind()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, geo: FlatWithWall());
        var p = await bench.EnterAsync(classId: 0, race: 0, x: Px, y: Py, z: Pz);

        Assert.Null(await bench.World.TryMoveAsync(p.Session, 400, Py, Pz, CancellationToken.None));
        Assert.True(p.Player.PathfindPending);

        bench.World.StopMove(p.Session);
        Assert.False(p.Player.PathfindPending);
        Assert.DoesNotContain(p.Player.ObjectId, bench.World.PathfindQueueSnapshot().Select(q => q.ObjectId));

        bench.World.RunSimulationStep();
        Assert.False(p.Player.MoveActive);
        Assert.Equal(Px, p.Player.X);
    }

    [Fact]
    public async Task Relocate_cancels_pending_pathfind()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, geo: FlatWithWall());
        var p = await bench.EnterAsync(classId: 0, race: 0, x: Px, y: Py, z: Pz);

        Assert.Null(await bench.World.TryMoveAsync(p.Session, 400, Py, Pz, CancellationToken.None));
        Assert.True(p.Player.PathfindPending);

        Relocate(bench.World, p.Player, Px + 500, Py, Pz);

        Assert.False(p.Player.PathfindPending);
        Assert.Empty(bench.World.PathfindQueueSnapshot());
    }

    [Fact]
    public async Task Death_cancels_pending_pathfind()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, geo: FlatWithWall());
        var p = await bench.EnterAsync(classId: 0, race: 0, x: Px, y: Py, z: Pz);

        Assert.Null(await bench.World.TryMoveAsync(p.Session, 400, Py, Pz, CancellationToken.None));
        Assert.True(p.Player.PathfindPending);

        bench.World.ApplyPlayerDeathOnStep(p.Player, killerObjectId: 0);
        Assert.False(p.Player.PathfindPending);
        Assert.Empty(bench.World.PathfindQueueSnapshot());
    }

    [Fact]
    public async Task New_blocked_move_while_running_stops_in_place_without_the_clip_leg()
    {
        var geo = FlatWithWall();
        int clipX = WallClipDestX(geo);
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, geo: geo);
        var p = await bench.EnterAsync(classId: 0, race: 0, x: Px, y: Py, z: Pz, clearRecorder: true);

        Assert.Null(await bench.World.TryMoveAsync(p.Session, 150, 400, Pz, CancellationToken.None));
        Assert.True(p.Player.MoveActive);
        int midX = p.Player.X;
        int midY = p.Player.Y;

        bench.Rec.Of(nameof(IWorldEventPublisher.FanoutMoveState)).Clear();
        Assert.Null(await bench.World.TryMoveAsync(p.Session, 400, Py, Pz, CancellationToken.None));

        Assert.True(p.Player.PathfindPending);
        Assert.False(p.Player.MoveActive);
        Assert.Equal(midX, p.Player.X);
        Assert.Equal(midY, p.Player.Y);
        Assert.NotEqual(clipX, p.Player.MoveDestX);
        Assert.Equal(midX, p.Player.MoveDestX);
        Assert.Equal(midY, p.Player.MoveDestY);
    }

    [Fact]
    public async Task Blocked_clip_30u_or_less_walks_clip_without_pathfind()
    {
        const int nearX = 175;
        const int nearY = Py;
        const int destX = 200;
        var geo = FlatWithWall();
        var (clipX, _, _) = geo.MoveCheck(nearX, nearY, Pz, destX, nearY, Pz, out bool blocked);
        Assert.True(blocked);
        double loss = MovementGeoPolicy.PlanarDistance(nearX, nearY, destX, nearY)
                      - MovementGeoPolicy.PlanarDistance(nearX, nearY, clipX, nearY);
        Assert.InRange(loss, 0, MovementGeoPolicy.PathfindMinClipLoss);

        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, geo: geo);
        var p = await bench.EnterAsync(classId: 0, race: 0, x: nearX, y: nearY, z: Pz, clearRecorder: true);

        Assert.Null(await bench.World.TryMoveAsync(p.Session, destX, nearY, Pz, CancellationToken.None));

        Assert.False(p.Player.PathfindPending);
        Assert.True(p.Player.MoveActive);
        Assert.Equal(clipX, p.Player.MoveDestX);
        Assert.Empty(bench.World.PathfindQueueSnapshot());
    }

    [Fact]
    public async Task Blocked_clip_over_30u_waits_for_pathfind()
    {
        var geo = FlatWithWall();
        int clipX = WallClipDestX(geo);
        double loss = MovementGeoPolicy.PlanarDistance(Px, Py, 400, Py)
                      - MovementGeoPolicy.PlanarDistance(Px, Py, clipX, Py);
        Assert.True(loss > MovementGeoPolicy.PathfindMinClipLoss);

        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, geo: geo);
        var p = await bench.EnterAsync(classId: 0, race: 0, x: Px, y: Py, z: Pz, clearRecorder: true);

        Assert.Null(await bench.World.TryMoveAsync(p.Session, 400, Py, Pz, CancellationToken.None));

        Assert.True(p.Player.PathfindPending);
        Assert.False(p.Player.MoveActive);
        Assert.NotEmpty(bench.World.PathfindQueueSnapshot());
    }
}